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

    /// <summary>
    /// Dựng lại attachment từ bản ghi JSON đã lưu trong <c>ScheduledNotification.Data</c>.
    /// <c>NotificationId</c> để <c>Guid.Empty</c> — <see cref="NotificationEntity.Create"/>
    /// gán lại sau khi có Id thật của thông báo.
    /// </summary>
    public static NotificationAttachment Restore(
        string? fileName, string? filePath, string? contentType, long fileSize)
        => Create(Guid.Empty, fileName ?? string.Empty, filePath ?? string.Empty,
            contentType ?? string.Empty, fileSize);
}

