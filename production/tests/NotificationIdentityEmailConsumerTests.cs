using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Xunit;

public sealed class NotificationIdentityEmailConsumerTests
{
    [Fact]
    public async Task ConfirmationConsumer_SendsFrontendLink()
    {
        var email = new RecordingEmailService();
        var notifications = new RecordingNotificationService();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Frontend:BaseUrl"] = "https://app.example.test"
            })
            .Build();
        var userId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var message = Message("identity.email_confirmation_requested",
            $$"""{"userId":"{{userId}}","email":"a@example.test","token":"a+b/c","purpose":"email_confirmation"}""");

        var consumer = new IdentityAccountEmailConsumer(
            email, config, new EmptyTemplateResolver(), new UnusedTemplateRenderer(), notifications,
            NullLogger<IdentityAccountEmailConsumer>.Instance);

        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal("a@example.test", email.To);
        Assert.Contains("https://app.example.test/auth/confirm-email", email.Body);
        Assert.Contains("token=a%2Bb%2Fc", email.Body);
        var idempotencyKey = email.IdempotencyKey;
        Assert.NotNull(idempotencyKey);
        Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$",
            idempotencyKey);
        Assert.Equal(idempotencyKey, EmailIdempotencyKey.ForMessage(
            "notification:identity-email-confirmation", message.Id));
        Assert.Equal(userId, notifications.RecordedUserId);
        Assert.Equal($"identity-email-confirmation:{message.Id:N}", notifications.RecordedDedupKey);
        Assert.DoesNotContain("token=", notifications.RecordedBody, StringComparison.OrdinalIgnoreCase);
        await consumer.HandleAsync(message, CancellationToken.None);
        Assert.Equal(idempotencyKey, email.IdempotencyKey);
    }

    [Fact]
    public async Task PasswordResetConsumer_SendsFrontendLink()
    {
        var email = new RecordingEmailService();
        var notifications = new RecordingNotificationService();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Frontend:BaseUrl"] = "https://app.example.test/"
            })
            .Build();
        var userId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var message = Message("identity.password_reset_requested",
            $$"""{"userId":"{{userId}}","email":"b@example.test","token":"reset token","purpose":"password_reset"}""");

        var consumer = new IdentityPasswordResetEmailConsumer(
            email, config, new EmptyTemplateResolver(), new UnusedTemplateRenderer(), notifications,
            NullLogger<IdentityPasswordResetEmailConsumer>.Instance);

        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal("b@example.test", email.To);
        Assert.Contains("https://app.example.test/auth/reset-password", email.Body);
        Assert.Contains("token=reset+token", email.Body);
        Assert.NotNull(email.IdempotencyKey);
        Assert.Equal(userId, notifications.RecordedUserId);
        Assert.DoesNotContain("reset token", notifications.RecordedBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reset token", notifications.RecordedData["ResetLink"].ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AccountActivatedManuallyConsumer_SendsActivationNoticeAndRecordsIt()
    {
        var email = new RecordingEmailService();
        var notifications = new RecordingNotificationService();
        var userId = Guid.Parse("33333333-3333-4333-8333-333333333333");
        var message = Message(
            IdentityEventTypes.AccountActivatedManually,
            $$"""{"userId":"{{userId}}","email":"c@example.test","displayName":"C User"}""");

        var consumer = new IdentityAccountActivatedManuallyEmailConsumer(
            email, new EmptyTemplateResolver(), new UnusedTemplateRenderer(), notifications,
            NullLogger<IdentityAccountActivatedManuallyEmailConsumer>.Instance);

        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal("c@example.test", email.To);
        Assert.Contains("đã được kích hoạt", email.Body);
        Assert.Equal(userId, notifications.RecordedUserId);
        Assert.Equal($"identity-account-activated-manually:{message.Id:N}", notifications.RecordedDedupKey);
        Assert.Equal("C User", notifications.RecordedData["Username"].ToString());
        Assert.Equal("c@example.test", notifications.RecordedData["Email"].ToString());
    }

    private static OutboxMessage Message(string eventType, string payload) =>
        new(
            Guid.NewGuid(),
            "identity",
            "test",
            eventType,
            payload,
            DateTimeOffset.UtcNow,
            null,
            0,
            DateTimeOffset.UtcNow,
            null,
            null);

    private sealed class RecordingEmailService : IEmailService
    {
        public string? To { get; private set; }
        public string? Body { get; private set; }
        public string? IdempotencyKey { get; private set; }

        public Task SendEmailAsync(
            string to, string subject, string body,
            List<EmailAttachment>? attachments = null,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            To = to;
            Body = body;
            IdempotencyKey = idempotencyKey;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public Guid? RecordedUserId { get; private set; }
        public string? RecordedBody { get; private set; }
        public Dictionary<string, object> RecordedData { get; private set; } = new();
        public string? RecordedDedupKey { get; private set; }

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
            RecordedUserId = userId;
            RecordedBody = body;
            RecordedData = data ?? new Dictionary<string, object>();
            RecordedDedupKey = dedupKey;
            return Task.FromResult(NotificationEntity.Create(userId, templateId,
                NotificationContent.CreateForEmail(subject, body), type, RecordedData));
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

    private sealed class EmptyTemplateResolver : INotificationTemplateResolver
    {
        public Task<NotificationTemplateResolution> ResolveAsync(
            string notificationKey, Guid? eventId, CancellationToken cancellationToken = default)
            => Task.FromResult(NotificationTemplateResolution.None);
    }

    private sealed class UnusedTemplateRenderer : ITemplateRenderingService
    {
        public Task<NotificationContent> RenderAsync(
            NotificationTemplate template, Dictionary<string, object> data)
            => throw new NotSupportedException();
    }
}
