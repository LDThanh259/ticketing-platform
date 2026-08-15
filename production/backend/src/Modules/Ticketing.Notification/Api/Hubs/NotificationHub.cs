using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Ticketing.Notification.Api.Hubs;

/// <summary>
/// SignalR Hub để gửi thông báo real-time.
/// Client gọi RegisterUser() sau khi connect; userId lấy từ claims, không tin client.
/// </summary>
[Authorize]
public class NotificationHub : Hub<INotificationHubClient>
{
    private readonly ILogger<NotificationHub> _logger;
    private static readonly ConcurrentDictionary<string, Guid> Connections = new();

    public NotificationHub(ILogger<NotificationHub> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Client gọi sau khi connect để tham gia group theo userId (từ claims).
    /// </summary>
    public Task RegisterUser()
    {
        var userId = GetUserIdFromClaims();
        if (userId == null)
        {
            throw new HubException("User is not authenticated.");
        }

        Connections[Context.ConnectionId] = userId.Value;
        var groupName = userId.Value.ToString();

        _logger.LogInformation(
            "User {UserId} registered with connection {ConnectionId}",
            userId, Context.ConnectionId);

        return Groups.AddToGroupAsync(Context.ConnectionId, groupName);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Connections.TryRemove(Context.ConnectionId, out var userId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, userId.ToString());
            _logger.LogInformation(
                "User {UserId} disconnected from connection {ConnectionId}",
                userId, Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }

    private Guid? GetUserIdFromClaims()
    {
        var sub = Context.User?.FindFirst("sub")?.Value
                  ?? Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(sub, out var id) ? id : null;
    }
}

public interface INotificationHubClient
{
    Task ReceiveNotification(object notification);
    Task NotificationRead(Guid notificationId);
}
