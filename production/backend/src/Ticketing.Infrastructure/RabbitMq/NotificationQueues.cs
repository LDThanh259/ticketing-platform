namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Tên queue RabbitMQ dùng chung cho toàn bộ modules.
/// </summary>
public static class NotificationQueues
{
    /// <summary>
    /// Queue nhận yêu cầu gửi thông báo chung từ các module khác.
    /// Payload: <see cref="Ticketing.Infrastructure.RabbitMq.Messages.GenericNotificationRequest"/>.
    /// </summary>
    public const string GenericRequest = "notification.generic-request";
}