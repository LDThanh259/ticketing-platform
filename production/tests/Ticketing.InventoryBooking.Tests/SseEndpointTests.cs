using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text.Json;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Api;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;
using Xunit;
using static Ticketing.InventoryBooking.Tests.AvailabilityRealtimeTestFakes;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 5 — test SSE endpoint response format.
/// Dùng TestHost (minimal, không cần Program.cs) để verify SSE response headers + body format.
/// </summary>
public class SseEndpointTests
{
    private static string ConnectionString =>
        (Environment.GetEnvironmentVariable("TICKETING_INV_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_inv_test;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=20;Connection Idle Lifetime=60";

    [Fact]
    public async Task SseStream_ReturnsCorrectHeadersAndFormat()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();

        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddRouting();
                        services.AddSingleton<IAvailabilityBroadcaster>(broadcaster);
                        services.AddSingleton<IShowAccessibilityChecker>(new FixedShowAccessibility(true));
                        services.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(ConnectionString));
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseEndpoints(endpoints => endpoints.MapInventoryEndpoints());
                    });
            })
            .StartAsync();

        var client = host.GetTestClient();

        // Gửi request SSE stream
        using var response = await client.GetAsync(
            $"/api/inventory/shows/{showId}/availability-stream",
            HttpCompletionOption.ResponseHeadersRead);

        response.EnsureSuccessStatusCode();
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());

        // Đọc event "connected" đầu tiên
        var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var firstLine = await reader.ReadLineAsync();
        var secondLine = await reader.ReadLineAsync();
        var blankLine = await reader.ReadLineAsync();

        // Định dạng SSE: "event: connected\ndata: {}\n\n" — dòng trống kết thúc event
        Assert.Equal("event: connected", firstLine);
        Assert.Equal("data: {}", secondLine);
        Assert.Equal("", blankLine);

        // Broadcast payload → verify dòng SSE thứ 2
        var payload = new AvailabilityChangedPayload(
            showId, "Seat", Guid.NewGuid(), "Held", null, 1);
        broadcaster.Broadcast([payload]);

        // Đọc event payload: "data: {json}\n\n" — skip dòng trống
        string? dataLine;
        do
        {
            dataLine = await reader.ReadLineAsync();
        }
        while (dataLine == "");

        Assert.NotNull(dataLine);
        Assert.StartsWith("data: ", dataLine);
        var json = dataLine.Substring(6);
        var received = JsonSerializer.Deserialize<AvailabilityChangedPayload>(json);
        Assert.NotNull(received);
        Assert.Equal(payload.TargetId, received.TargetId);
    }

    [Fact]
    public async Task SseStream_OnlyDeliversForSubscribedShow()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();

        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddRouting();
                        services.AddSingleton<IAvailabilityBroadcaster>(broadcaster);
                        services.AddSingleton<IShowAccessibilityChecker>(new FixedShowAccessibility(true));
                        services.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(ConnectionString));
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseEndpoints(endpoints => endpoints.MapInventoryEndpoints());
                    });
            })
            .StartAsync();

        var client = host.GetTestClient();

        using var response = await client.GetAsync(
            $"/api/inventory/shows/{showA}/availability-stream",
            HttpCompletionOption.ResponseHeadersRead);

        // Broadcast cho show khác
        broadcaster.Broadcast([new AvailabilityChangedPayload(
            showB, "Seat", Guid.NewGuid(), "Held", null, 1)]);

        var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        // Đọc dòng connected + dòng trống kết thúc event
        await reader.ReadLineAsync(); // event: connected
        await reader.ReadLineAsync(); // data: {}
        await reader.ReadLineAsync(); // "" (dòng trống)

        // Không có payload nào khác (showB không tới showA) — read sẽ timeout
        var cts = new CancellationTokenSource(500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await reader.ReadLineAsync(cts.Token);
        });
    }

    [Fact]
    public async Task SnapshotRest_ReturnsInventoryState()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();

        // Seed 1 unit + 1 bucket cho show
        await using (var db = new InventoryDbContext(
            new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ConnectionString).Options))
        {
            db.InventoryUnits.Add(new InventoryUnit
            {
                Id = Guid.NewGuid(),
                ShowId = showId,
                TicketTypeId = Guid.NewGuid(),
                SeatDefinitionId = Guid.NewGuid(),
                RowLabel = "A",
                SeatNumber = "1",
                Status = InventoryUnitStatus.Available,
                Version = 0
            });
            db.InventoryBuckets.Add(new InventoryBucket
            {
                Id = Guid.NewGuid(),
                ShowId = showId,
                TicketTypeId = Guid.NewGuid(),
                SellableCapacity = 100,
                SoldQuantity = 10,
                HeldQuantity = 5
            });
            await db.SaveChangesAsync();
        }

        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddRouting();
                        services.AddSingleton<IAvailabilityBroadcaster>(broadcaster);
                        services.AddSingleton<IShowAccessibilityChecker>(new FixedShowAccessibility(true));
                        services.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(ConnectionString));
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseEndpoints(endpoints => endpoints.MapInventoryEndpoints());
                    });
            })
            .StartAsync();

        var client = host.GetTestClient();
        var response = await client.GetAsync($"/api/inventory/shows/{showId}/availability");
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Minimal API mặc định camelCase JSON
        Assert.Equal(showId, root.GetProperty("showId").GetGuid());
        Assert.Equal(1, root.GetProperty("seats").GetArrayLength());
        Assert.Equal(1, root.GetProperty("buckets").GetArrayLength());
        // Available = 100 - 10 - 5 = 85
        Assert.Equal(85, root.GetProperty("buckets")[0].GetProperty("available").GetInt32());
    }
}
