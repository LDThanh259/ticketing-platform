namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// File đính kèm của thông báo.
/// </summary>
public class NotificationAttachment
{
    public Guid Id { get; private set; }
    public Guid NotificationId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string FilePath { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long FileSize { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private NotificationAttachment() { }

    /// <summary>
    /// Gán NotificationId khi attachment được thêm vào Notification (fixup FK).
    /// </summary>
    public void AssignNotificationId(Guid notificationId)
    {
        NotificationId = notificationId;
    }

    public static NotificationAttachment Create(
        Guid notificationId, string fileName, string filePath, string contentType, long fileSize)
        => new()
        {
            Id = Guid.NewGuid(),
            NotificationId = notificationId,
            FileName = fileName,
            FilePath = filePath,
            ContentType = contentType,
            FileSize = fileSize,
            CreatedAt = DateTime.UtcNow
        };
}

