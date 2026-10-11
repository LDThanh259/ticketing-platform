using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Api;

/// <summary>
/// Realtime availability endpoints (ADR-011).
/// - Snapshot REST: source cho initial load, reconnect và gap recovery (SignalR KHÔNG
///   thay thế được — event realtime không durable/exactly-once, đề án §10).
/// - SSE stream: transport LEGACY trong cửa sổ migration SignalR (đề án §4) — giữ chạy
///   song song, đánh giá deprecated; xóa ở release cleanup khi frontend chuyển xong.
/// Transport đích: AvailabilityHub tại /hubs/availability.
/// </summary>
public static class InventoryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/inventory");

        // Snapshot REST — trạng thái hiện tại của toàn bộ tồn kho show.
        // FE dùng cho initial load, reconnect và gap recovery khi SignalR mất event
        // (sequence gap / version lùi). snapshotVersion/serverTime hỗ trợ kiểm tra gap.
        group.MapGet("/shows/{showId}/availability", async Task<IResult> (
            Guid showId,
            InventoryDbContext db,
            IShowAccessibilityChecker showAccessibility,
            CancellationToken ct) =>
        {
            if (!await showAccessibility.IsSubscribableAsync(showId, ct))
                return Results.NotFound();

            var dbNow = await db.Database.SqlQueryRaw<DateTime>("SELECT NOW() AS \"Value\"").SingleAsync(ct);

            var expiredGaHolds = await db.InventoryBucketHolds
                .AsNoTracking()
                .Where(h => !h.Released && h.ExpiresAt <= dbNow)
                .GroupBy(h => h.BucketId)
                .Select(g => new { BucketId = g.Key, Quantity = g.Sum(h => h.Quantity) })
                .ToDictionaryAsync(x => x.BucketId, x => x.Quantity, ct);

            var seats = await db.InventoryUnits
                .AsNoTracking()
                .Where(u => u.ShowId == showId)
                .Select(u => new
                {
                    u.Id,
                    u.TicketTypeId,
                    u.SeatDefinitionId,
                    Status = u.Status == InventoryUnitStatus.Held
                        && u.HoldExpiresAt != null
                        && u.HoldExpiresAt <= dbNow
                            ? InventoryUnitStatus.Available
                            : u.Status,
                    u.Version,
                    u.RowLabel,
                    u.SeatNumber
                })
                .ToListAsync(ct);

            var buckets = await db.InventoryBuckets
                .AsNoTracking()
                .Where(b => b.ShowId == showId)
                .Select(b => new
                {
                    b.Id,
                    b.TicketTypeId,
                    b.Version,
                    Available = b.SellableCapacity - b.SoldQuantity - b.HeldQuantity
                })
                .ToListAsync(ct);
            var adjustedBuckets = buckets.Select(b => new
            {
                b.Id,
                b.TicketTypeId,
                b.Version,
                Available = b.Available + expiredGaHolds.GetValueOrDefault(b.Id)
            }).ToList();

            return Results.Ok(new
            {
                ShowId = showId,
                SnapshotVersion = Math.Max(
                    seats.Count == 0 ? 0L : seats.Max(s => (long)s.Version),
                    adjustedBuckets.Count == 0 ? 0L : adjustedBuckets.Max(b => b.Version)),
                ServerTime = DateTime.SpecifyKind(dbNow, DateTimeKind.Utc),
                Seats = seats,
                Buckets = adjustedBuckets
            });
        });

        // SSE stream — LEGACY trong cửa sổ migration SignalR (đề án §4: "Phase migration:
        // SignalR + SSE cùng hoạt động"; deprecate sau ít nhất một release, KHÔNG xóa ngay).
        // Được nuôi bởi FanoutAvailabilityRealtimePublisher; transport đích là AvailabilityHub.
        group.MapGet("/shows/{showId}/availability-stream", async Task<IResult> (
            Guid showId,
            IAvailabilityBroadcaster broadcaster,
            IShowAccessibilityChecker showAccessibility,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!await showAccessibility.IsSubscribableAsync(showId, ct))
                return Results.NotFound();

            var response = http.Response;
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Connection = "keep-alive";
            response.Headers["Deprecation"] = "true";
            response.Headers["Link"] =
                "</hubs/availability>; rel=\"alternate\"; title=\"SignalR availability hub\"";

            var reader = broadcaster.Subscribe(showId);

            // Gửi event "connected" ban đầu — client biết stream đã mở
            await response.WriteAsync("event: connected\ndata: {}\n\n", ct);
            await response.Body.FlushAsync(ct);

            try
            {
                await foreach (var payload in reader.ReadAllAsync(ct))
                {
                    var json = JsonSerializer.Serialize(payload);
                    await response.WriteAsync($"data: {json}\n\n", ct);
                    await response.Body.FlushAsync(ct);
                }
            }
            finally
            {
                broadcaster.Unsubscribe(showId, reader);
            }

            return Results.Empty;
        });

        return endpoints;
    }
}
