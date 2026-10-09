namespace Ticketing.Notification.Application.Interfaces;

/// <summary>
/// Dịch vụ gửi Email (Brevo API v3).
/// </summary>
public interface IEmailService
{
    /// <param name="idempotencyKey">
    /// Stable UUID for retried outbox deliveries. The Brevo adapter forwards it to its
    /// transactional-email idempotency header so a send accepted just before a crash is not repeated.
    /// </param>
    Task SendEmailAsync(
        string to, string subject, string body,
        List<EmailAttachment>? attachments = null,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// DTO file đính kèm email.
/// </summary>
public class EmailAttachment
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public byte[] Content { get; set; } = Array.Empty<byte>();
}
