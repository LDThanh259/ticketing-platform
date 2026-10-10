namespace Ticketing.Notification.Infrastructure.Email;

/// <summary>
/// Cấu hình Email qua Brevo API v3. Section: Notification:Email.
/// </summary>
public class EmailConfiguration
{
    public string ApiKey { get; set; } = string.Empty;
    public string FromEmail { get; set; } = "noreply@localhost";
    public string? FromName { get; set; }
    public bool SandboxMode { get; set; }
    public int MaxSendsPerSecond { get; set; } = 5;
}
