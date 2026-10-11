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
        var consumer = new IdentityPasswordResetEmailConsumer(
            email,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Frontend:BaseUrl"] = "https://rentup.example/"
            }).Build(),
            new FakeTemplateResolver(template),
            new TemplateRenderingService(),
            NullLogger<IdentityPasswordResetEmailConsumer>.Instance);

        await consumer.HandleAsync(Outbox(
            "identity.password_reset_requested",
            new { userId = Guid.NewGuid(), email = "user@example.com", token = "a+b/c", purpose = "password_reset" }),
            CancellationToken.None);

        Assert.Equal("Đặt lại mật khẩu", email.Subject);
        Assert.Contains("https://rentup.example/auth/reset-password?", email.Body);
        Assert.Contains("token=a%2bb%2fc", email.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Otp", email.Body, StringComparison.OrdinalIgnoreCase);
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
        var consumer = new IdentityPasswordChangedEmailConsumer(
            email,
            new FakeTemplateResolver(template),
            new TemplateRenderingService(),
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
