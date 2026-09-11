using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Api.Hubs;

/// <summary>
/// SignalR hub cho realtime availability (đề án refactor SSE → SignalR).
///
/// Quy tắc bắt buộc (đề án §4/§6):
/// - Route /hubs/availability — KHÔNG dùng chung NotificationHub, group namespace hay event contract.
/// - Group name chỉ tạo từ server: <see cref="SignalRAvailabilityPublisher.GroupName"/>
///   ("availability:show:{showId:N}") — client không tự truyền group.
/// - showId được validate qua <see cref="IShowAccessibilityChecker"/> (show tồn tại +
///   public/chưa kết thúc) trước khi add group.
/// - Không nhận userId từ client để định danh subscription; subscription theo ConnectionId.
/// - SubscribeShow idempotent (AddToGroupAsync + dictionary idempotent theo thiết kế).
/// - OnDisconnectedAsync: SignalR tự cleanup groups khi connection rớt, nhưng state phụ
///   (mapping connection → shows phục vụ log/trace) phải tự dọn.
/// </summary>
[Authorize]
public sealed class AvailabilityHub(
    IShowAccessibilityChecker showAccessibility,
    IConfiguration configuration,
    ILogger<AvailabilityHub> logger) : Hub<IAvailabilityHubClient>
{
    private readonly int _maxSubscriptionsPerConnection =
        Math.Max(1, configuration.GetValue("Inventory:MaxAvailabilitySubscriptionsPerConnection", 20));

    /// <summary>
    /// State phụ theo connection (log/trace + defensive unsubscribe): ConnectionId → các show
    /// đang subscribe. Chỉ sống trên instance hiện tại — KHÔNG phải shared state đa instance.
    /// </summary>
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, byte>> SubscribedShows = new();

    /// <summary>
    /// Vào nhóm cập nhật của một show. Idempotent: gọi nhiều lần với cùng showId vẫn an toàn.
    /// Ném HubException khi show không tồn tại/không còn mở → client thấy lỗi và resync snapshot.
    /// </summary>
    public async Task SubscribeShow(Guid showId)
    {
        if (!await showAccessibility.IsSubscribableAsync(showId, Context.ConnectionAborted))
        {
            logger.LogWarning(
                "Availability subscription rejected for show {ShowId} (unknown or closed), connection {ConnectionId}.",
                showId, Context.ConnectionId);
            throw new HubException($"Show {showId} is not available for availability subscription.");
        }

        var shows = SubscribedShows.GetOrAdd(Context.ConnectionId, _ => new());
        if (!shows.ContainsKey(showId) && shows.Count >= _maxSubscriptionsPerConnection)
        {
            logger.LogWarning(
                "Availability subscription limit reached for connection {ConnectionId}.",
                Context.ConnectionId);
            throw new HubException("Availability subscription limit reached.");
        }

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            SignalRAvailabilityPublisher.GroupName(showId));

        shows[showId] = 0;
    }

    /// <summary>
    /// Rời nhóm cập nhật của một show. Idempotent: unsubcribe show chưa từng subscribe là no-op.
    /// </summary>
    public async Task UnsubscribeShow(Guid showId)
    {
        await Groups.RemoveFromGroupAsync(
            Context.ConnectionId,
            SignalRAvailabilityPublisher.GroupName(showId));

        if (SubscribedShows.TryGetValue(Context.ConnectionId, out var shows))
        {
            shows.TryRemove(showId, out _);
        }

        logger.LogInformation(
            "Connection {ConnectionId} unsubscribed from availability of show {ShowId}.",
            Context.ConnectionId, showId);
    }

    public override Task OnConnectedAsync()
    {
        logger.LogInformation(
            "Availability hub connection {ConnectionId} connected.",
            Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        // Groups do SignalR tự remove khi connection mất; ở đây chỉ dọn state phụ.
        SubscribedShows.TryRemove(Context.ConnectionId, out _);

        logger.LogInformation(
            "Availability hub connection {ConnectionId} disconnected (error: {Error}).",
            Context.ConnectionId, exception?.Message ?? "none");

        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Số show đang được một connection subscribe (dùng cho test/diagnostics).
    /// </summary>
    internal static int TrackedShowCount(string connectionId) =>
        SubscribedShows.TryGetValue(connectionId, out var shows) ? shows.Count : 0;
}
