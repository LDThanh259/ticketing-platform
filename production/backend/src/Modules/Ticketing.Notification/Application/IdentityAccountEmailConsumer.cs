using System.Net;
using System.Text.Json;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;

namespace Ticketing.Notification.Application;

public sealed class IdentityAccountEmailConsumer(
    IEmailService email,
    IConfiguration configuration,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    ILogger<IdentityAccountEmailConsumer> logger) : IOutboxMessageConsumer
{
    public string EventType => "identity.email_confirmation_requested";

    public string ConsumerName => "notification:identity-email-confirmation";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = IdentityEmailConsumerHelpers.Read(message);
        var link = IdentityEmailConsumerHelpers.BuildLink(configuration, "auth/confirm-email", evt);
        var resolution = await templateResolver.ResolveAsync(
            NotificationTemplateConstants.IdentityRegistration, eventId: null, ct);

        if (resolution.Suppressed)
        {
            logger.LogInformation("Identity registration email is disabled by notification configuration.");
            return;
        }

        var data = new Dictionary<string, object>
        {
            ["Username"] = evt.Email,
            ["ConfirmationLink"] = link
        };
        if (resolution.Template is { } template && !template.IsEmailEnabled)
        {
            logger.LogInformation("Identity registration email channel is disabled by notification configuration.");
            return;
        }

        var content = resolution.Template is { } enabledTemplate
            ? await templateRendering.RenderAsync(enabledTemplate, data)
            : null;

        await email.SendEmailAsync(
            evt.Email,
            content?.EmailSubject ?? "Xac nhan email",
            content?.EmailBody ?? $"Chao ban,\n\nVui long xac nhan email tai: {link}\n\nNeu ban khong yeu cau, hay bo qua email nay.",
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);
        logger.LogInformation("Queued identity confirmation email for user {UserId}.", evt.UserId);
    }
}

public sealed class IdentityPasswordResetEmailConsumer(
    IEmailService email,
    IConfiguration configuration,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    ILogger<IdentityPasswordResetEmailConsumer> logger)
    : IOutboxMessageConsumer
{
    public string EventType => "identity.password_reset_requested";

    public string ConsumerName => "notification:identity-password-reset";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = IdentityEmailConsumerHelpers.Read(message);
        var link = IdentityEmailConsumerHelpers.BuildLink(configuration, "auth/reset-password", evt);
        var resolution = await templateResolver.ResolveAsync(
            NotificationTemplateConstants.IdentityForgotPassword, eventId: null, ct);

        if (resolution.Suppressed || resolution.Template is { IsEmailEnabled: false })
        {
            logger.LogInformation("Identity password reset email is disabled by notification configuration.");
            return;
        }

        var data = new Dictionary<string, object>
        {
            ["Username"] = evt.Email,
            ["ResetLink"] = link
        };
        var content = resolution.Template is { } template
            ? await templateRendering.RenderAsync(template, data)
            : null;

        await email.SendEmailAsync(
            evt.Email,
            content?.EmailSubject ?? "Đặt lại mật khẩu",
            content?.EmailBody ?? $"Chào bạn,\n\nĐặt lại mật khẩu tại: {link}\n\nNếu bạn không yêu cầu, hãy bỏ qua email này.",
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);
        logger.LogInformation("Queued identity password reset email for user {UserId}.", evt.UserId);
    }
}

public sealed class IdentityPasswordChangedEmailConsumer(
    IEmailService email,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    ILogger<IdentityPasswordChangedEmailConsumer> logger) : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string EventType => "identity.password_changed";

    public string ConsumerName => "notification:identity-password-changed";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = JsonSerializer.Deserialize<IdentityPasswordChangedPayload>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException($"Cannot deserialize password changed payload from message {message.Id}.");

        var resolution = await templateResolver.ResolveAsync(
            NotificationTemplateConstants.ChangePasswordSuccess, eventId: null, ct);
        if (resolution.Suppressed || resolution.Template is { IsEmailEnabled: false })
        {
            logger.LogInformation("Password changed email is disabled by notification configuration.");
            return;
        }

        var data = new Dictionary<string, object>
        {
            ["Username"] = evt.Username ?? evt.Email,
            ["Time"] = evt.TimeUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture)
        };
        var content = resolution.Template is { } template
            ? await templateRendering.RenderAsync(template, data)
            : null;

        await email.SendEmailAsync(
            evt.Email,
            content?.EmailSubject ?? "Mật khẩu tài khoản đã được thay đổi",
            content?.EmailBody ?? $"Mật khẩu tài khoản của bạn đã được thay đổi lúc {data["Time"]}. Nếu không phải bạn, hãy liên hệ bộ phận hỗ trợ.",
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);
        logger.LogInformation("Queued password changed email for user {UserId}.", evt.UserId);
    }
}

file static class IdentityEmailConsumerHelpers
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IdentityEmailPayload Read(OutboxMessage message) =>
        JsonSerializer.Deserialize<IdentityEmailPayload>(message.PayloadJson, JsonOptions)
        ?? throw new InvalidOperationException($"Cannot deserialize identity email payload from message {message.Id}");

    public static string BuildLink(IConfiguration configuration, string path, IdentityEmailPayload evt)
    {
        var baseUrl = configuration["Frontend:BaseUrl"]
            ?? configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?.FirstOrDefault()
            ?? "http://localhost:5173";
        return $"{baseUrl.TrimEnd('/')}/{path}?userId={evt.UserId:D}&token={WebUtility.UrlEncode(evt.Token)}";
    }
}

public sealed record IdentityEmailPayload(Guid UserId, string Email, string Token, string Purpose);
public sealed record IdentityPasswordChangedPayload(Guid UserId, string Email, string? Username, DateTime TimeUtc);
