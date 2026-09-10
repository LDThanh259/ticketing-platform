using System.Net;
using System.Text.Json;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Application;

public sealed class IdentityAccountEmailConsumer(
    IEmailService email,
    IConfiguration configuration,
    ILogger<IdentityAccountEmailConsumer> logger) : IOutboxMessageConsumer
{
    public string EventType => "identity.email_confirmation_requested";

    public string ConsumerName => "notification:identity-email-confirmation";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = IdentityEmailConsumerHelpers.Read(message);
        var link = IdentityEmailConsumerHelpers.BuildLink(configuration, "auth/confirm-email", evt);
        await email.SendEmailAsync(
            evt.Email,
            "Xac nhan email",
            $"Chao ban,\n\nVui long xac nhan email tai: {link}\n\nNeu ban khong yeu cau, hay bo qua email nay.");
        logger.LogInformation("Queued identity confirmation email for user {UserId}.", evt.UserId);
    }
}

public sealed class IdentityPasswordResetEmailConsumer(
    IEmailService email,
    IConfiguration configuration,
    ILogger<IdentityPasswordResetEmailConsumer> logger)
    : IOutboxMessageConsumer
{
    public string EventType => "identity.password_reset_requested";

    public string ConsumerName => "notification:identity-password-reset";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = IdentityEmailConsumerHelpers.Read(message);
        var link = IdentityEmailConsumerHelpers.BuildLink(configuration, "auth/reset-password", evt);
        await email.SendEmailAsync(
            evt.Email,
            "Dat lai mat khau",
            $"Chao ban,\n\nDat lai mat khau tai: {link}\n\nNeu ban khong yeu cau, hay bo qua email nay.");
        logger.LogInformation("Queued identity password reset email for user {UserId}.", evt.UserId);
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
