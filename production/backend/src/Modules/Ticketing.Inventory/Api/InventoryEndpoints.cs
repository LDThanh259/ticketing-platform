using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Api;

/// <summary>
/// SSE endpoint realtime availability (ADR-011) + snapshot REST.
/// Mount trong Program.cs qua extension method (không dùng controller — SSE cần
/// quyền kiểm soát response stream đặc biệt).
/// </summary>
public static class InventoryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/inventory");

        // Snapshot REST — trạng thái hiện tại của toàn bộ tồn kho show (đồng bộ lại khi SSE mất)
        group.MapGet("/shows/{showId}/availability", async (
            Guid showId,
            InventoryDbContext db,
            CancellationToken ct) =>
        {
            var seats = await db.InventoryUnits
                .AsNoTracking()
                .Where(u => u.ShowId == showId)
                .Select(u => new
                {
                    u.Id,
                    u.Status,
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
                    Available = b.SellableCapacity - b.SoldQuantity - b.HeldQuantity
                })
                .ToListAsync(ct);

            return Results.Ok(new
            {
                ShowId = showId,
                Seats = seats,
                Buckets = buckets
            });
        });

        // SSE stream — giữ connection mở, đẩy "data: {...}\n\n" khi có thay đổi
        group.MapGet("/shows/{showId}/availability-stream", async (
            Guid showId,
            IAvailabilityBroadcaster broadcaster,
            HttpContext http,
            CancellationToken ct) =>
        {
            var response = http.Response;
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Connection = "keep-alive";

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

            return Task.CompletedTask;
        });

        return endpoints;
    }
}
