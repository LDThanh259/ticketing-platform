namespace Ticketing.Notification.Infrastructure.PushNotification;

/// <summary>
/// Cấu hình Firebase Admin SDK. Section: Notification:Firebase.
/// </summary>
public class FirebaseConfiguration
{
    public string ProjectId { get; set; } = string.Empty;
    public string CredentialPath { get; set; } = string.Empty;
    public int DefaultTtlHours { get; set; } = 72;
    public int MaxRetryAttempts { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 60;
}
