namespace Ticketing.Notification.Application.Interfaces;

/// <summary>
/// Dịch vụ gửi Email (Brevo API v3).
/// </summary>
public interface IEmailService
{
    Task SendEmailAsync(string to, string subject, string body, List<EmailAttachment>? attachments = null);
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
