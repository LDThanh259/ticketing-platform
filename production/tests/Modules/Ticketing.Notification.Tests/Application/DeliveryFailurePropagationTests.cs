using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Tests.Fakes;
using Xunit;

namespace Ticketing.Notification.Tests.Application;

/// <summary>
/// Chống lỗi gửi bị coi là đã xử lý xong (P1).
///
/// <para>Trước khi sửa, <c>DispatchAsync</c> nuốt exception của provider và trả về bình
/// thường, nên caller ở tầng outbox coi message là xong và ACK. Hạ tầng có retry/DLQ nhưng
/// không bao giờ được kích hoạt, và một lỗi Brevo/FCM tạm thời thành lần gửi thất bại cuối.</para>
/// </summary>
public sealed class DeliveryFailurePropagationTests
{
    private static NotificationTemplate EmailTemplate()
    {
        var template = NotificationTemplate.Create("test.key", "Test");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        return template;
    }

    private static NotificationTemplate PushTemplate()
    {
        var template = NotificationTemplate.Create("test.key", "Test");
        template.UpdateChannelConfig(push: true, email: false, sms: false);
        return template;
    }

    private static NotificationUser SeedRecipient(NotificationDbContext context)
    {
        var user = new NotificationUser(Guid.NewGuid(), "user@example.com", null, "user");
        context.NotificationUsers.Add(user);
        context.SaveChanges();
        return user;
    }

    [Fact]
    public async Task ProviderFailure_Throws_SoOutboxWorkerCanRetry()
    {
        await using var context = TestDb.Create(nameof(ProviderFailure_Throws_SoOutboxWorkerCanRetry));
        var recipient = SeedRecipient(context);

        var harness = NotificationServiceHarness.Create(
            context,
            EmailTemplate(),
            email: new FakeEmailService { AlwaysFail = true });

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.CreateNotificationAsync(
                recipient.Id, "test.key", new Dictionary<string, object>(), NotificationType.System));
    }

    [Fact]
    public async Task ProviderFailure_IsRecordedOnTheNotification()
    {
        await using var context = TestDb.Create(nameof(ProviderFailure_IsRecordedOnTheNotification));
        var recipient = SeedRecipient(context);

        var harness = NotificationServiceHarness.Create(
            context,
            EmailTemplate(),
            email: new FakeEmailService { AlwaysFail = true });

        var error = await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.CreateNotificationAsync(
                recipient.Id, "test.key", new Dictionary<string, object>(), NotificationType.System));

        var stored = await context.Notifications
            .Include(n => n.Logs)
            .SingleAsync(n => n.Id == error.NotificationId);

        Assert.Equal(NotificationStatus.Failed, stored.Status);
        Assert.Contains(stored.Logs, l =>
            l.Channel == NotificationChannel.Email && l.Status == NotificationLogStatus.Failed);
        Assert.Contains(NotificationChannel.Email, error.FailedChannels);
    }

    [Fact]
    public async Task MissingEmail_IsNotDispatched_AndDoesNotFailTheDelivery()
    {
        await using var context = TestDb.Create(nameof(MissingEmail_IsNotDispatched_AndDoesNotFailTheDelivery));

        // Không có hàng NotificationUsers → không có email để gửi.
        var userId = Guid.NewGuid();
        var harness = NotificationServiceHarness.Create(context, EmailTemplate());

        // Không được ném: thiếu dữ liệu người nhận là bỏ qua có chủ ý, retry sẽ vô ích
        // và cuối cùng bị quarantine. Kênh Email cũng không được gọi provider.
        var notification = await harness.Service.CreateNotificationAsync(
            userId, "test.key", new Dictionary<string, object>(), NotificationType.System);

        Assert.Equal(0, harness.Email.SendCount);

        var stored = await context.Notifications
            .Include(n => n.Logs)
            .SingleAsync(n => n.Id == notification.Id);

        // Kênh Email không được chọn vào danh sách gửi, nên không có log Email:
        // ResolveDeliveryChannelsAsync bỏ qua kênh khi không có địa chỉ, thay vì chọn
        // rồi đánh dấu Skipped. Điều cần bảo vệ là gửi InApp vẫn thành công.
        Assert.DoesNotContain(stored.Logs, l => l.Channel == NotificationChannel.Email);
        Assert.Contains(stored.Logs, l =>
            l.Channel == NotificationChannel.InApp && l.Status == NotificationLogStatus.Success);
        Assert.Equal(NotificationStatus.Sent, stored.Status);
    }

    [Fact]
    public async Task Retry_SendsOnlyTheFailedChannel_AndReusesTheSameNotification()
    {
        await using var context = TestDb.Create(
            nameof(Retry_SendsOnlyTheFailedChannel_AndReusesTheSameNotification));
        var recipient = SeedRecipient(context);

        var email = new FakeEmailService { FailuresBeforeSuccess = 1 };
        var harness = NotificationServiceHarness.Create(context, EmailTemplate(), email);

        const string dedupKey = "payment.confirmed:msg-1";

        // Lần 1 — provider hỏng.
        var first = await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.CreateNotificationAsync(
                recipient.Id, "test.key", new Dictionary<string, object>(),
                NotificationType.System, dedupKey: dedupKey));

        // Lần 2 — cùng dedupKey phải gặp lại CHÍNH thông báo cũ, không tạo bản ghi mới.
        var second = await harness.Service.CreateNotificationAsync(
            recipient.Id, "test.key", new Dictionary<string, object>(),
            NotificationType.System, dedupKey: dedupKey);

        Assert.Equal(first.NotificationId, second.Id);
        Assert.Equal(1, await context.Notifications.CountAsync());
        Assert.Equal(2, email.SendCount);
    }

    [Fact]
    public async Task Retry_DoesNotResendChannelsThatAlreadySucceeded()
    {
        await using var context = TestDb.Create(
            nameof(Retry_DoesNotResendChannelsThatAlreadySucceeded));
        var recipient = SeedRecipient(context);

        var signalRCountAfterFirst = 0;
        var harness = NotificationServiceHarness.Create(
            context,
            EmailTemplate(),
            email: new FakeEmailService { FailuresBeforeSuccess = 1 });

        const string dedupKey = "payment.confirmed:msg-2";

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.CreateNotificationAsync(
                recipient.Id, "test.key", new Dictionary<string, object>(),
                NotificationType.System, dedupKey: dedupKey));

        signalRCountAfterFirst = harness.SignalR.SentTo.Count;
        Assert.Equal(1, signalRCountAfterFirst);

        await harness.Service.CreateNotificationAsync(
            recipient.Id, "test.key", new Dictionary<string, object>(),
            NotificationType.System, dedupKey: dedupKey);

        // Kênh InApp đã thành công ở lần 1 → không gửi lại, dù lần 2 chạy qua mọi kênh.
        Assert.Equal(signalRCountAfterFirst, harness.SignalR.SentTo.Count);
    }

    [Fact]
    public async Task Retry_RespectsTemplateSuppressionAppliedAfterFirstAttempt()
    {
        await using var context = TestDb.Create(
            nameof(Retry_RespectsTemplateSuppressionAppliedAfterFirstAttempt));
        var recipient = SeedRecipient(context);
        var email = new FakeEmailService { AlwaysFail = true };
        var harness = NotificationServiceHarness.Create(context, EmailTemplate(), email);
        const string dedupKey = "payment.confirmed:suppressed";

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.CreateNotificationAsync(
                recipient.Id, "test.key", new Dictionary<string, object>(),
                NotificationType.System, dedupKey: dedupKey));

        harness.Resolver.Suppressed = true;
        await Assert.ThrowsAsync<NotificationSuppressedException>(() =>
            harness.Service.CreateNotificationAsync(
                recipient.Id, "test.key", new Dictionary<string, object>(),
                NotificationType.System, dedupKey: dedupKey));

        Assert.Equal(1, email.SendCount);
        Assert.Single(await context.Notifications.ToListAsync());
    }

    [Fact]
    public async Task FcmRetry_SendsOnlyTokensThatFailedPreviously()
    {
        await using var context = TestDb.Create(nameof(FcmRetry_SendsOnlyTokensThatFailedPreviously));
        var userId = Guid.NewGuid();
        const string deliveredToken = "device-already-delivered";
        const string failedToken = "device-transient-failure";
        context.UserDeviceTokens.AddRange(
            UserDeviceToken.Create(userId, deliveredToken, DeviceType.Mobile, "ios", "1"),
            UserDeviceToken.Create(userId, failedToken, DeviceType.Mobile, "ios", "1"));
        await context.SaveChangesAsync();

        var harness = NotificationServiceHarness.Create(context, PushTemplate());
        harness.Push.Results.Enqueue(new PushNotificationResult
        {
            SuccessCount = 1,
            FailureCount = 1,
            SuccessfulTokens = [deliveredToken]
        });
        harness.Push.Results.Enqueue(new PushNotificationResult
        {
            SuccessCount = 1,
            SuccessfulTokens = [failedToken]
        });
        const string dedupKey = "push.partial:message-1";

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.CreateNotificationAsync(
                userId, "test.key", new Dictionary<string, object>(),
                NotificationType.System, dedupKey: dedupKey));

        await harness.Service.CreateNotificationAsync(
            userId, "test.key", new Dictionary<string, object>(),
            NotificationType.System, dedupKey: dedupKey);

        Assert.Equal(2, harness.Push.SentTokenBatches.Count);
        Assert.Equal(new[] { deliveredToken, failedToken }, harness.Push.SentTokenBatches[0].Order());
        Assert.Equal(new[] { failedToken }, harness.Push.SentTokenBatches[1]);
    }

    [Fact]
    public void DedupKey_IsDeterministic_AndDistinctPerKey()
    {
        var a1 = NotificationDedupKey.ToNotificationId("payment.confirmed:msg-1");
        var a2 = NotificationDedupKey.ToNotificationId("payment.confirmed:msg-1");
        var b = NotificationDedupKey.ToNotificationId("payment.confirmed:msg-2");

        Assert.Equal(a1, a2);
        Assert.NotEqual(a1, b);
        Assert.NotEqual(Guid.Empty, a1);
    }
}
