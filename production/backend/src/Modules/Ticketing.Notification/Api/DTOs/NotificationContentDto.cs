namespace Ticketing.Notification.Api.DTOs;

/// <summary>
/// Nội dung thông báo theo từng kênh.
/// </summary>
public class NotificationContentDto
{
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? PushImageUrl { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailBody { get; set; }
    public string? EmailImageUrl { get; set; }
    public string? SmsContent { get; set; }
}
