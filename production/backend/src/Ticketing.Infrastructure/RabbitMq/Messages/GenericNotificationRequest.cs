namespace Ticketing.Infrastructure.RabbitMq.Messages;

/// <summary>
/// Message chuẩn để các module khác yêu cầu tạo thông báo qua RabbitMQ
/// (publish vào <see cref="Ticketing.Infrastructure.RabbitMq.NotificationQueues.GenericRequest"/>).
/// Contract đặt ở tầng Infrastructure dùng chung — module phát sinh sự kiện
/// không cần tham chiếu module Notification.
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