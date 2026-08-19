using Microsoft.AspNetCore.SignalR;
using Ticketing.Notification.Api.Hubs;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Api.Services;

/// <summary>
/// Gửi thông báo real-time tới group của user qua SignalR.
/// </summary>
public class SignalRNotificationService(
    IHubContext<NotificationHub, INotificationHubClient> hubContext,
    ILogger<SignalRNotificationService> logger)
    : ISignalRNotificationService
{
    private readonly IHubContext<NotificationHub, INotificationHubClient> _hubContext = hubContext;
    private readonly ILogger<SignalRNotificationService> _logger = logger;

    public async Task SendNotificationToUserAsync(Guid userId, object notification)
    {
        try
        {
            await _hubContext.Clients
                .Group(userId.ToString())
                .ReceiveNotification(notification);

            _logger.LogInformation(
                "Sent SignalR notification to user {UserId}", userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error sending SignalR notification to user {UserId}", userId);
        }
    }

    public async Task NotifyNotificationReadAsync(Guid userId, Guid notificationId)
    {
        try
        {
            await _hubContext.Clients
                .Group(userId.ToString())
                .NotificationRead(notificationId);

            _logger.LogInformation(
                "Notified user {UserId} that notification {NotificationId} was read",
                userId, notificationId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error notifying notification read to user {UserId}", userId);
        }
    }
}
