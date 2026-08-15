namespace Ticketing.Notification.Domain.Constants;

/// <summary>
/// Hằng số hạ tầng của module Notification.
/// Queue RabbitMQ dùng chung để các module khác publish yêu cầu gửi thông báo.
/// </summary>
public static class NotificationConstants
{
    /// <summary>
    /// Queue nhận yêu cầu gửi thông báo chung từ các module khác.
    /// Payload: <see cref="Ticketing.Notification.Application.Messages.GenericNotificationRequest"/>.
    /// </summary>
    public const string GenericRequestQueue = "notification.generic-request";
}
