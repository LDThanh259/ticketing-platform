namespace Ticketing.Notification.Application.Messages;

/// <summary>
/// Message chuẩn để các module khác gửi yêu cầu tạo thông báo qua RabbitMQ.
/// Publish vào queue: notification.generic-request.
/// </summary>
public class GenericNotificationRequest
{
    public required Guid TargetUserId { get; init; }
    public required string TemplateCode { get; init; }
    public Dictionary<string, object> Data { get; init; } = new();
    public int? NotificationType { get; init; }
    public string? ActionCode { get; init; }
    public Dictionary<string, object>? Payload { get; init; }
}
