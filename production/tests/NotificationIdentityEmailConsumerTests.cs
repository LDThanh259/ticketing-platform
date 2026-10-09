using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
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
            email, config, new EmptyTemplateResolver(), new UnusedTemplateRenderer(),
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
        await consumer.HandleAsync(message, CancellationToken.None);
        Assert.Equal(idempotencyKey, email.IdempotencyKey);
    }

    [Fact]
    public async Task PasswordResetConsumer_SendsFrontendLink()
    {
        var email = new RecordingEmailService();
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
            email, config, new EmptyTemplateResolver(), new UnusedTemplateRenderer(),
            NullLogger<IdentityPasswordResetEmailConsumer>.Instance);

        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal("b@example.test", email.To);
        Assert.Contains("https://app.example.test/auth/reset-password", email.Body);
        Assert.Contains("token=reset+token", email.Body);
        Assert.NotNull(email.IdempotencyKey);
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
