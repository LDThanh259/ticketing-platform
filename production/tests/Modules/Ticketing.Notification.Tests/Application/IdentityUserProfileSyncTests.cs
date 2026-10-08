using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Tests.Fakes;
using Xunit;

namespace Ticketing.Notification.Tests.Application;

/// <summary>
/// Đồng bộ hồ sơ người dùng từ Identity (P1).
///
/// <para>Trước khi sửa, bảng <c>NotificationUsers</c> chỉ được tạo và đọc — KHÔNG có mã nào
/// ghi vào. Mọi thông báo đi qua service đều không tìm được email/số điện thoại, kênh tương
/// ứng bị bỏ qua trong im lặng và người dùng không nhận được gì.</para>
/// </summary>
public sealed class IdentityUserProfileSyncTests
{
    private static OutboxMessage Message(Guid userId, string? email, string? phone, string? username)
        => new(
            Id: Guid.NewGuid(),
            AggregateType: "identity.user",
            AggregateId: userId.ToString("D"),
            EventType: "identity.user_profile_changed",
            PayloadJson: JsonSerializer.Serialize(new
            {
                userId,
                email,
                phoneNumber = phone,
                username
            }),
            OccurredAt: DateTimeOffset.UtcNow,
            PublishedAt: null,
            Attempts: 0,
            NextAttemptAt: DateTimeOffset.UtcNow,
            LeaseUntil: null,
            LastError: null);

    private static IdentityUserProfileChangedConsumer CreateConsumer(NotificationDbContext context)
        => new(context, new InMemoryInboxRepository(),
            NullLogger<IdentityUserProfileChangedConsumer>.Instance);

    [Fact]
    public async Task FirstEvent_CreatesTheMirrorRow_SoEmailChannelCanResolve()
    {
        await using var context = TestDb.Create(nameof(FirstEvent_CreatesTheMirrorRow_SoEmailChannelCanResolve));
        var userId = Guid.NewGuid();

        await CreateConsumer(context).HandleAsync(
            Message(userId, "user@example.com", "0900000000", "user"), CancellationToken.None);

        var mirror = await context.NotificationUsers.SingleAsync(u => u.Id == userId);
        Assert.Equal("user@example.com", mirror.Email);
        Assert.Equal("0900000000", mirror.PhoneNumber);
    }

    [Fact]
    public async Task RepeatEvent_UpdatesInPlace_AndDoesNotDuplicate()
    {
        await using var context = TestDb.Create(nameof(RepeatEvent_UpdatesInPlace_AndDoesNotDuplicate));
        var userId = Guid.NewGuid();
        var consumer = CreateConsumer(context);

        await consumer.HandleAsync(
            Message(userId, "old@example.com", "0900000000", "user"), CancellationToken.None);
        await consumer.HandleAsync(
            Message(userId, "new@example.com", "0911111111", "user"), CancellationToken.None);

        Assert.Equal(1, await context.NotificationUsers.CountAsync());
        var mirror = await context.NotificationUsers.SingleAsync(u => u.Id == userId);
        Assert.Equal("new@example.com", mirror.Email);
        Assert.Equal("0911111111", mirror.PhoneNumber);
    }

    [Fact]
    public async Task IdenticalReplay_IsANoOp()
    {
        await using var context = TestDb.Create(nameof(IdenticalReplay_IsANoOp));
        var userId = Guid.NewGuid();
        var consumer = CreateConsumer(context);
        var message = Message(userId, "user@example.com", null, "user");

        await consumer.HandleAsync(message, CancellationToken.None);
        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal(1, await context.NotificationUsers.CountAsync());
    }

    [Fact]
    public async Task BlankContactInfo_IsStoredAsNull_NotEmptyString()
    {
        await using var context = TestDb.Create(nameof(BlankContactInfo_IsStoredAsNull_NotEmptyString));
        var userId = Guid.NewGuid();

        await CreateConsumer(context).HandleAsync(
            Message(userId, "  ", "", "user"), CancellationToken.None);

        var mirror = await context.NotificationUsers.SingleAsync(u => u.Id == userId);

        // Chuỗi rỗng sẽ đi qua kiểm tra IsNullOrWhiteSpace ở tầng dispatch, nhưng vẫn làm
        // bẩn index email/phone — lưu null là dạng đúng của vùng dữ liệu này.
        Assert.Null(mirror.Email);
        Assert.Null(mirror.PhoneNumber);
    }

    [Fact]
    public async Task MessageWithoutUserId_IsSkipped_NotThrown()
    {
        await using var context = TestDb.Create(nameof(MessageWithoutUserId_IsSkipped_NotThrown));
        var message = new OutboxMessage(
            Id: Guid.NewGuid(), AggregateType: "identity.user", AggregateId: "x",
            EventType: "identity.user_profile_changed",
            PayloadJson: JsonSerializer.Serialize(new { email = "a@b.c" }),
            OccurredAt: DateTimeOffset.UtcNow, PublishedAt: null, Attempts: 0,
            NextAttemptAt: DateTimeOffset.UtcNow, LeaseUntil: null, LastError: null);

        await CreateConsumer(context).HandleAsync(message, CancellationToken.None);

        Assert.Equal(0, await context.NotificationUsers.CountAsync());
    }

    [Fact]
    public async Task EndToEnd_SyncedProfile_ResolvesTheEmailChannel()
    {
        await using var context = TestDb.Create(nameof(EndToEnd_SyncedProfile_ResolvesTheEmailChannel));
        var userId = Guid.NewGuid();

        var template = NotificationTemplate.Create("e2e.key", "E2E");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        context.NotificationTemplates.Add(template);
        context.SaveChanges();

        await CreateConsumer(context).HandleAsync(
            Message(userId, "user@example.com", null, "user"), CancellationToken.None);

        var harness = NotificationServiceHarness.Create(context, template);

        // Trước khi sửa: email null → kênh Email bị bỏ qua, không có gì được gửi.
        await harness.Service.CreateNotificationAsync(
            userId, "e2e.key", new Dictionary<string, object>(), NotificationType.System);

        Assert.Equal(1, harness.Email.SendCount);
    }
}
