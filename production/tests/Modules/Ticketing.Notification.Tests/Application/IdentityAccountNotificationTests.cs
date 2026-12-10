using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Tests.Fakes;
using Xunit;

namespace Ticketing.Notification.Tests.Application;

public sealed class IdentityAccountNotificationTests
{
    [Fact]
    public async Task PasswordResetConsumer_RendersConfiguredResetLinkTemplate()
    {
        var template = Template(
            NotificationTemplateConstants.IdentityForgotPassword,
            "Đặt lại mật khẩu",
            "Xin chào {{Username}}. Mở {{ResetLink}}.",
            ["Username", "ResetLink"]);
        var email = new RecordingEmailService();
        var notifications = new RecordingNotificationService();
        var consumer = new IdentityPasswordResetEmailConsumer(
            email,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Frontend:BaseUrl"] = "https://rentup.example/"
            }).Build(),
            new FakeTemplateResolver(template),
            new TemplateRenderingService(),
            notifications,
            NullLogger<IdentityPasswordResetEmailConsumer>.Instance);

        await consumer.HandleAsync(Outbox(
            "identity.password_reset_requested",
            new { userId = Guid.NewGuid(), email = "user@example.com", token = "a+b/c", purpose = "password_reset" }),
            CancellationToken.None);

        Assert.Equal("Đặt lại mật khẩu", email.Subject);
        Assert.Contains("https://rentup.example/auth/reset-password?", email.Body);
        Assert.Contains("token=a%2bb%2fc", email.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Otp", email.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(NotificationType.Security, notifications.RecordedType);
        Assert.DoesNotContain("a+b/c", notifications.RecordedBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("a%2bb%2fc", notifications.RecordedBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PasswordChangedConsumer_RendersConfiguredSecurityNotice()
    {
        var template = Template(
            NotificationTemplateConstants.ChangePasswordSuccess,
            "Mật khẩu đã đổi",
            "{{Username}} lúc {{Time}}",
            ["Username", "Time"]);
        var email = new RecordingEmailService();
        var notifications = new RecordingNotificationService();
        var consumer = new IdentityPasswordChangedEmailConsumer(
            email,
            new FakeTemplateResolver(template),
            new TemplateRenderingService(),
            notifications,
            NullLogger<IdentityPasswordChangedEmailConsumer>.Instance);

        await consumer.HandleAsync(Outbox(
            "identity.password_changed",
            new
            {
                userId = Guid.NewGuid(),
                email = "user@example.com",
                username = "user",
                timeUtc = new DateTime(2026, 10, 6, 12, 30, 0, DateTimeKind.Utc),
                changeType = "change"
            }),
            CancellationToken.None);

        Assert.Equal("Mật khẩu đã đổi", email.Subject);
        Assert.Equal("user lúc 2026-10-06 12:30 UTC", email.Body);
        Assert.Equal(NotificationType.Security, notifications.RecordedType);
        Assert.StartsWith("identity-password-changed:", notifications.RecordedDedupKey);
    }

    private static NotificationTemplate Template(
        string code, string subject, string body, List<string> variables)
    {
        var template = NotificationTemplate.Create(code, code);
        template.AddVersion(string.Empty, string.Empty, string.Empty,
            subject, body, string.Empty, string.Empty, variables, "vi");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        return template;
    }

    private static OutboxMessage Outbox(string type, object payload)
        => new(Guid.NewGuid(), "identity.user", Guid.NewGuid().ToString("D"), type,
            JsonSerializer.Serialize(payload), DateTimeOffset.UtcNow, null, 0,
            DateTimeOffset.UtcNow, null, null);

    private sealed class RecordingNotificationService : INotificationService
    {
        public NotificationType RecordedType { get; private set; }
        public string RecordedBody { get; private set; } = string.Empty;
        public string RecordedDedupKey { get; private set; } = string.Empty;

        public Task<NotificationEntity> RecordSentEmailAsync(
            Guid userId,
            Guid? templateId,
            string subject,
            string body,
            Dictionary<string, object>? data,
            NotificationType type,
            string dedupKey,
            CancellationToken cancellationToken = default)
        {
            RecordedType = type;
            RecordedBody = body;
            RecordedDedupKey = dedupKey;
            return Task.FromResult(NotificationEntity.Create(userId, templateId,
                NotificationContent.CreateForEmail(subject, body), type, data));
        }

        public Task<NotificationEntity> CreateNotificationAsync(Guid userId, string templateCode,
            Dictionary<string, object> data, NotificationType type, string? actionCode = null,
            Dictionary<string, object>? payload = null, List<NotificationAttachment>? attachments = null,
            NotificationPriority priority = NotificationPriority.Normal, Guid? eventId = null,
            string? dedupKey = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SendEssentialEmailAsync(Guid userId, string templateCode,
            Dictionary<string, object> data, Guid eventId, string dedupKey,
            IReadOnlyList<EmailAttachment> qrImages, CancellationToken cancellationToken = default,
            Guid? eventBannerMediaId = null, string? recipientEmail = null)
            => throw new NotSupportedException();

        public Task<NotificationEntity> CreateManualNotificationAsync(Guid userId,
            NotificationContent content, NotificationType type, List<NotificationChannel> channels,
            string? actionCode = null, Dictionary<string, object>? payload = null,
            List<NotificationAttachment>? attachments = null,
            NotificationPriority priority = NotificationPriority.Normal)
            => throw new NotSupportedException();

        public Task<ScheduledNotification> ScheduleNotificationAsync(Guid userId, string templateCode,
            Dictionary<string, object> data, NotificationType type, DateTime scheduledAt,
            string? actionCode = null, Dictionary<string, object>? payload = null,
            List<NotificationAttachment>? attachments = null,
            NotificationPriority priority = NotificationPriority.Normal)
            => throw new NotSupportedException();

        public Task<NotificationEntity> SendScheduledNotificationAsync(ScheduledNotification scheduled)
            => throw new NotSupportedException();

        public Task<NotificationPreview> PreviewNotificationAsync(string templateCode,
            Dictionary<string, object> data)
            => throw new NotSupportedException();

        public Task MarkAsReadAsync(Guid notificationId, Guid userId)
            => throw new NotSupportedException();

        public Task<ScheduledNotificationCancellationResult> CancelScheduledNotificationAsync(
            Guid scheduleId, Guid userId)
            => throw new NotSupportedException();
    }

    private sealed class RecordingEmailService : IEmailService
    {
        public string? To { get; private set; }
        public string? Subject { get; private set; }
        public string? Body { get; private set; }
        public string? IdempotencyKey { get; private set; }

        public Task SendEmailAsync(
            string to, string subject, string body,
            List<EmailAttachment>? attachments = null,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            To = to;
            Subject = subject;
            Body = body;
            IdempotencyKey = idempotencyKey;
            return Task.CompletedTask;
        }
    }
}
