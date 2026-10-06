using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Tests.Fakes;
using Xunit;

namespace Ticketing.Notification.Tests.Application;

/// <summary>
/// Lịch gửi phải giữ đúng hành vi mà yêu cầu ban đầu đã đặt (P1).
///
/// <para>Trước khi sửa, <c>ScheduleNotificationAsync</c> nhét actionCode/payload/attachment
/// vào <c>Data</c> rồi <c>SendScheduledNotificationAsync</c> không đọc lại, priority cũng rơi
/// về Normal — thông báo lên lịch mất hết ý nghĩa so với lúc gửi tức thì.</para>
/// </summary>
public sealed class ScheduledNotificationRestoreTests
{
    private static NotificationTemplate BuildTemplate(NotificationDbContext context)
    {
        var template = NotificationTemplate.Create("sched.test", "Scheduled test");
        template.AddVersion(
            "Tiêu đề", "Nội dung", string.Empty,
            "Chủ đề", "<p>Nội dung</p>", string.Empty, "sms",
            new List<string>(), "vi");
        template.UpdateChannelConfig(push: false, email: false, sms: false);
        context.NotificationTemplates.Add(template);
        context.SaveChanges();
        return template;
    }

    [Fact]
    public async Task ScheduledSend_RestoresActionCode_Payload_Attachments_AndPriority()
    {
        await using var context = TestDb.Create(
            nameof(ScheduledSend_RestoresActionCode_Payload_Attachments_AndPriority));
        var template = BuildTemplate(context);
        var harness = NotificationServiceHarness.Create(context, template);

        var userId = Guid.NewGuid();
        var payload = new Dictionary<string, object> { ["OrderId"] = "abc" };
        var attachments = new List<NotificationAttachment>
        {
            NotificationAttachment.Restore("ve.pdf", "/media/ve.pdf", "application/pdf", 1024)
        };

        var scheduled = await harness.Service.ScheduleNotificationAsync(
            userId, "sched.test", new Dictionary<string, object>(), NotificationType.Order,
            harness.Clock.UtcNow.AddHours(1),
            actionCode: "view-order",
            payload: payload,
            attachments: attachments,
            priority: NotificationPriority.High);

        // Worker gửi khi tới giờ.
        harness.Clock.UtcNow = scheduled.ScheduledAt.AddMinutes(1);
        scheduled.TryClaim(harness.Clock.UtcNow);

        var notification = await harness.Service.SendScheduledNotificationAsync(scheduled);

        Assert.Equal("view-order", notification.ActionCode);
        Assert.Equal(NotificationPriority.High, notification.Priority);
        Assert.Contains("OrderId", notification.Payload.Keys);
        Assert.Single(notification.Attachments);
        Assert.Equal("/media/ve.pdf", notification.Attachments[0].FilePath);

        // Bản phục hồi là entity mới, nên phải được gán lại NotificationId của thông báo
        // thật — nếu còn Guid.Empty thì insert sẽ vi phạm khóa ngoại.
        Assert.Equal(notification.Id, notification.Attachments[0].NotificationId);
    }

    [Fact]
    public async Task SentNotification_Data_DoesNotLeakSchedulingInternals()
    {
        await using var context = TestDb.Create(
            nameof(SentNotification_Data_DoesNotLeakSchedulingInternals));
        var template = BuildTemplate(context);
        var harness = NotificationServiceHarness.Create(context, template);

        var scheduled = await harness.Service.ScheduleNotificationAsync(
            Guid.NewGuid(), "sched.test", new Dictionary<string, object> { ["Keep"] = "me" },
            NotificationType.Order, harness.Clock.UtcNow.AddHours(1),
            actionCode: "act");

        harness.Clock.UtcNow = scheduled.ScheduledAt.AddMinutes(1);
        scheduled.TryClaim(harness.Clock.UtcNow);

        var notification = await harness.Service.SendScheduledNotificationAsync(scheduled);

        // Biến nghiệp vụ của người dùng vẫn còn...
        Assert.Contains("Keep", notification.Data.Keys);
        // ...nhưng khoá nội bộ của thuật toán lịch gửi thì không lọt vào thông báo.
        Assert.DoesNotContain(ScheduledNotification.KeyActionCode, notification.Data.Keys);
        Assert.DoesNotContain(ScheduledNotification.KeyPayload, notification.Data.Keys);
        Assert.DoesNotContain(ScheduledNotification.KeyRetryCount, notification.Data.Keys);
    }

    [Fact]
    public async Task ScheduledSend_IsRejected_WhenAlreadyProcessed()
    {
        await using var context = TestDb.Create(nameof(ScheduledSend_IsRejected_WhenAlreadyProcessed));
        var template = BuildTemplate(context);
        var harness = NotificationServiceHarness.Create(context, template);

        var scheduled = await harness.Service.ScheduleNotificationAsync(
            Guid.NewGuid(), "sched.test", new Dictionary<string, object>(), NotificationType.System,
            harness.Clock.UtcNow.AddHours(1));

        scheduled.MarkAsSent();
        harness.Clock.UtcNow = scheduled.ScheduledAt.AddMinutes(1);

        // Worker khác gọi lại một lịch đã gửi — phải bị từ chối, không gửi trùng.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            harness.Service.SendScheduledNotificationAsync(scheduled));
    }

    [Fact]
    public async Task ScheduledSend_IsRejected_WhenBackingOff()
    {
        await using var context = TestDb.Create(nameof(ScheduledSend_IsRejected_WhenBackingOff));
        var template = BuildTemplate(context);
        var harness = NotificationServiceHarness.Create(context, template);

        var scheduled = await harness.Service.ScheduleNotificationAsync(
            Guid.NewGuid(), "sched.test", new Dictionary<string, object>(), NotificationType.System,
            harness.Clock.UtcNow.AddHours(1));

        harness.Clock.UtcNow = scheduled.ScheduledAt.AddMinutes(1);
        scheduled.TryClaim(harness.Clock.UtcNow);
        scheduled.RecordFailedAttempt(harness.Clock.UtcNow);

        // Đang chờ backoff → không được gửi sớm.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            harness.Service.SendScheduledNotificationAsync(scheduled));

        var stored = await context.ScheduledNotifications.SingleAsync();
        Assert.Equal(ScheduledNotificationStatus.Pending, stored.Status);
    }

    [Fact]
    public async Task ScheduledRetry_MarksScheduleSentAfterExistingNotificationSucceeds()
    {
        await using var context = TestDb.Create(
            nameof(ScheduledRetry_MarksScheduleSentAfterExistingNotificationSucceeds));
        var template = BuildTemplate(context);
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        context.SaveChanges();
        var email = new FakeEmailService { FailuresBeforeSuccess = 1 };
        var harness = NotificationServiceHarness.Create(context, template, email);
        var userId = Guid.NewGuid();
        context.NotificationUsers.Add(new NotificationUser(userId, "scheduled@example.com", null, "scheduled"));
        await context.SaveChangesAsync();
        var scheduled = await harness.Service.ScheduleNotificationAsync(
            userId, "sched.test", new Dictionary<string, object>(),
            NotificationType.System, harness.Clock.UtcNow.AddMinutes(1));
        harness.Clock.UtcNow = scheduled.ScheduledAt.AddSeconds(1);
        scheduled.TryClaim(harness.Clock.UtcNow);

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.SendScheduledNotificationAsync(scheduled));

        scheduled.RecordFailedAttempt(harness.Clock.UtcNow);
        await context.SaveChangesAsync();
        harness.Clock.UtcNow = scheduled.NextAttemptAtUtc()!.Value.AddSeconds(1);
        Assert.True(scheduled.TryClaim(harness.Clock.UtcNow));

        await harness.Service.SendScheduledNotificationAsync(scheduled);

        Assert.Equal(ScheduledNotificationStatus.Sent, scheduled.Status);
        Assert.Equal(ScheduledNotificationStatus.Sent,
            await context.ScheduledNotifications.AsNoTracking().Select(s => s.Status).SingleAsync());
        Assert.Equal(2, email.SendCount);
    }

    [Fact]
    public async Task CancelScheduled_WorksWithInMemoryProvider()
    {
        await using var context = TestDb.Create(nameof(CancelScheduled_WorksWithInMemoryProvider));
        var template = BuildTemplate(context);
        var harness = NotificationServiceHarness.Create(context, template);
        var userId = Guid.NewGuid();
        var scheduled = await harness.Service.ScheduleNotificationAsync(
            userId, "sched.test", new Dictionary<string, object>(),
            NotificationType.System, harness.Clock.UtcNow.AddMinutes(1));

        var result = await harness.Service.CancelScheduledNotificationAsync(scheduled.Id, userId);

        Assert.Equal(ScheduledNotificationCancellationResult.Cancelled, result);
        Assert.Equal(ScheduledNotificationStatus.Cancelled, scheduled.Status);
    }

}
