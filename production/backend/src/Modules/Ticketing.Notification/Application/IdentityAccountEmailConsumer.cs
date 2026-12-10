using System.Net;
using System.Text.Json;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application;

public sealed class IdentityAccountEmailConsumer(
    IEmailService email,
    IConfiguration configuration,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    INotificationService notifications,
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

        var subject = content?.EmailSubject ?? "Xac nhan email";
        var body = content?.EmailBody ?? $"Chao ban,\n\nVui long xac nhan email tai: {link}\n\nNeu ban khong yeu cau, hay bo qua email nay.";
        await email.SendEmailAsync(
            evt.Email,
            subject,
            body,
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);

        // Chỉ ghi nhận sau khi provider chấp nhận email. Bản ghi lưu nội dung đã
        // che token: màn quản trị là nhật ký gửi, không phải nơi phát lại link kích hoạt.
        var recordedBody = body.Replace(link, "[liên kết xác thực đã được gửi tới người dùng]", StringComparison.Ordinal);
        await notifications.RecordSentEmailAsync(
            evt.UserId,
            resolution.Template?.Id,
            subject,
            recordedBody,
            new Dictionary<string, object>
            {
                ["Username"] = evt.Email,
                ["ConfirmationLink"] = "[đã gửi kèm email]"
            },
            NotificationType.Security,
            $"identity-email-confirmation:{message.Id:N}",
            ct);
        logger.LogInformation("Queued identity confirmation email for user {UserId}.", evt.UserId);
    }
}

public sealed class IdentityAccountActivatedManuallyEmailConsumer(
    IEmailService email,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    INotificationService notifications,
    ILogger<IdentityAccountActivatedManuallyEmailConsumer> logger) : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string EventType => IdentityEventTypes.AccountActivatedManually;

    public string ConsumerName => "notification:identity-account-activated-manually";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = JsonSerializer.Deserialize<IdentityAccountActivatedManuallyPayload>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException($"Cannot deserialize account activated payload from message {message.Id}.");
        if (string.IsNullOrWhiteSpace(evt.Email))
        {
            logger.LogWarning("Account activated event {MessageId} has no recipient email; skipping.", message.Id);
            return;
        }

        var resolution = await templateResolver.ResolveAsync(
            NotificationTemplateConstants.AccountActivatedManually, eventId: null, ct);
        if (resolution.Suppressed || resolution.Template is { IsEmailEnabled: false })
        {
            logger.LogInformation("Account activated email is disabled by notification configuration.");
            return;
        }

        var data = new Dictionary<string, object>
        {
            ["Username"] = string.IsNullOrWhiteSpace(evt.DisplayName) ? evt.Email : evt.DisplayName,
            ["Email"] = evt.Email
        };
        var content = resolution.Template is { } template
            ? await templateRendering.RenderAsync(template, data)
            : null;

        var subject = content?.EmailSubject ?? "Tài khoản của bạn đã được kích hoạt";
        var body = content?.EmailBody
            ?? $"Chào bạn,\n\nTài khoản gắn với email {evt.Email} đã được kích hoạt và bạn có thể đăng nhập ngay. Nếu bạn không yêu cầu thao tác này, hãy liên hệ bộ phận hỗ trợ.";
        await email.SendEmailAsync(
            evt.Email,
            subject,
            body,
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);

        await notifications.RecordSentEmailAsync(
            evt.UserId,
            resolution.Template?.Id,
            subject,
            body,
            data,
            NotificationType.Security,
            $"identity-account-activated-manually:{message.Id:N}",
            ct);
        logger.LogInformation("Queued account activated email for user {UserId}.", evt.UserId);
    }
}

public sealed class IdentityPasswordResetEmailConsumer(
    IEmailService email,
    IConfiguration configuration,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    INotificationService notifications,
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

        var subject = content?.EmailSubject ?? "Đặt lại mật khẩu";
        var body = content?.EmailBody ?? $"Chào bạn,\n\nĐặt lại mật khẩu tại: {link}\n\nNếu bạn không yêu cầu, hãy bỏ qua email này.";
        await email.SendEmailAsync(
            evt.Email,
            subject,
            body,
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);

        // Bản ghi quản trị không được lưu token đặt lại mật khẩu. Email thật vẫn
        // chứa link đầy đủ; chỉ snapshot trong danh sách đã gửi bị che đi.
        var recordedBody = body.Replace(link, "[liên kết đặt lại mật khẩu đã được gửi tới người dùng]", StringComparison.Ordinal);
        await notifications.RecordSentEmailAsync(
            evt.UserId,
            resolution.Template?.Id,
            subject,
            recordedBody,
            new Dictionary<string, object>
            {
                ["Username"] = evt.Email,
                ["ResetLink"] = "[đã gửi kèm email]"
            },
            NotificationType.Security,
            $"identity-password-reset:{message.Id:N}",
            ct);
        logger.LogInformation("Queued identity password reset email for user {UserId}.", evt.UserId);
    }
}

public sealed class IdentityPasswordChangedEmailConsumer(
    IEmailService email,
    INotificationTemplateResolver templateResolver,
    ITemplateRenderingService templateRendering,
    INotificationService notifications,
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

        var subject = content?.EmailSubject ?? "Mật khẩu tài khoản đã được thay đổi";
        var body = content?.EmailBody ?? $"Mật khẩu tài khoản của bạn đã được thay đổi lúc {data["Time"]}. Nếu không phải bạn, hãy liên hệ bộ phận hỗ trợ.";
        await email.SendEmailAsync(
            evt.Email,
            subject,
            body,
            idempotencyKey: EmailIdempotencyKey.ForMessage(ConsumerName, message.Id),
            cancellationToken: ct);

        await notifications.RecordSentEmailAsync(
            evt.UserId,
            resolution.Template?.Id,
            subject,
            body,
            data,
            NotificationType.Security,
            $"identity-password-changed:{message.Id:N}",
            ct);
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
public sealed record IdentityAccountActivatedManuallyPayload(Guid UserId, string Email, string? DisplayName);
