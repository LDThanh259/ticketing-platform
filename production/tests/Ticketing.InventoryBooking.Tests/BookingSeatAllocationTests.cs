using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// D10a (chốt 2026-09-30) — Booking ghi allocation ghế bền vững ngay khi tạo order.
///
/// <para>Ticketing <c>TicketIssuer</c> đọc allocation qua contract Booking và ghi snapshot
/// <c>SeatLabel</c>/<c>SectionId</c>/<c>MapVersionId</c> lên <c>tickets</c>; Booking không
/// suy ordinal bằng cách sắp xếp ID và không đọc DbContext nội bộ của Inventory/Catalog.</para>
///
/// <para>Mọi test chạy trên PostgreSQL thật của fixture và tự reset trước mỗi test.</para>
/// </summary>
[Collection("BookingPublicApi")]
public sealed class BookingSeatAllocationTests(BookingPublicApiFixture fixture) : IAsyncLifetime
{
    public async Task InitializeAsync() => await fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiredSeat_CanBeOrderedAgain_WithoutLosingSnapshots(bool sweepInventory)
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        using var clientA = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var clientB = fixture.CreateClient(BookingPublicApiFixture.ActorB);
        var holdA = await HoldAsync(clientA, seats);
        var orderA = await CreateOrderAsync(clientA, holdA, 1, 0, "expired-a");
        await using var db = fixture.CreateBookingDb();
        var original = await db.OrderItemSeatAllocations.AsNoTracking().SingleAsync();
        var originalOrder = await db.Orders.AsNoTracking().SingleAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE holds SET "ExpiresAt" = NOW() - INTERVAL '1 minute' WHERE "Id" = {holdA}""");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE orders SET "ExpiresAt" = NOW() - INTERVAL '1 minute' WHERE "Id" = {orderA}""");
        await using (var inventory = fixture.CreateInventoryDb())
        {
            await inventory.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE inventory_units SET "HoldExpiresAt" = NOW() - INTERVAL '1 minute' WHERE "Id" = {seats[0]}""");
            if (sweepInventory)
            {
                var service = new Ticketing.Inventory.Application.InventoryReservationService(
                    inventory, new Ticketing.Inventory.Application.NullAvailabilityNotifier());
                var now = await inventory.Database.SqlQueryRaw<DateTime>("SELECT NOW() AS \"Value\"").SingleAsync();
                Assert.Equal(1, await service.ReleaseExpiredBatchAsync(100, now, CancellationToken.None));
            }
        }

        // The new checkout must also work before the order expiry sweeper runs.
        var holdB = await HoldAsync(clientB, seats);
        var orderB = await CreateOrderAsync(clientB, holdB, 1, 0, "reclaimed-b");
        using var replay = await clientB.SendAsync(fixture.OrderRequest(
            holdB, fixture.ExpectedTotal(1, 0), "order-reclaimed-b"));
        Assert.True(replay.IsSuccessStatusCode);
        Assert.Equal(orderB, await ReadIdAsync(replay, "orderId"));
        var rows = await db.OrderItemSeatAllocations.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        var preserved = rows.Single(a => a.Id == original.Id);
        Assert.Equal(original.SeatLabel, preserved.SeatLabel);
        Assert.Equal(original.SectionId, preserved.SectionId);
        Assert.Equal(original.MapVersionId, preserved.MapVersionId);
        Assert.All(rows, a => Assert.Equal(seats[0], a.InventoryUnitId));
        Assert.NotNull(preserved.ReleasedAt);
        Assert.Single(rows, a => a.ReleasedAt is null);
        var oldOrder = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderA);
        Assert.Equal(originalOrder.AmountMinor, oldOrder.AmountMinor);
        Assert.Equal(originalOrder.Currency, oldOrder.Currency);
        Assert.Equal(2, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task ConcurrentActors_ReclaimingExpiredSeat_OnlyOneCanHoldAndOrder()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        using var clientA = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var clientB = fixture.CreateClient(BookingPublicApiFixture.ActorB);
        var oldHold = await HoldAsync(clientA, seats);
        await CreateOrderAsync(clientA, oldHold, 1, 0, "old-contended");
        await using var db = fixture.CreateBookingDb();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE holds SET "ExpiresAt" = NOW() - INTERVAL '1 minute' WHERE "Id" = {oldHold}""");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE orders SET "ExpiresAt" = NOW() - INTERVAL '1 minute' WHERE "HoldId" = {oldHold}""");
        await using (var inventory = fixture.CreateInventoryDb())
            await inventory.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE inventory_units SET "HoldExpiresAt" = NOW() - INTERVAL '1 minute' WHERE "Id" = {seats[0]}""");
        var clients = new[] { clientA, clientB };
        var responses = await Task.WhenAll(clients.Select(client => client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = seats.Select(id => new { inventoryUnitId = id }), gaItems = Array.Empty<object>() },
            $"contended-{Guid.NewGuid():N}"))));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            var winner = Array.FindIndex(responses, response => response.StatusCode == HttpStatusCode.Created);
            var hold = await ReadIdAsync(responses[winner], "holdId");
            await CreateOrderAsync(clients[winner], hold, 1, 0, "contended-winner");
            await using var inventory = fixture.CreateInventoryDb();
            Assert.Equal(hold, (await inventory.InventoryUnits.SingleAsync(unit => unit.Id == seats[0])).ActiveHoldId);
            Assert.Equal(2, await db.Orders.CountAsync());
            Assert.Equal(2, await db.OrderItemSeatAllocations.CountAsync());
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task CancelPendingOrder_ReleasesAllocationAtomically_AndAllowsResale()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        using var first = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var next = fixture.CreateClient(BookingPublicApiFixture.ActorB);
        var hold = await HoldAsync(first, seats);
        var order = await CreateOrderAsync(first, hold, 1, 0, "cancel-original");
        using var response = await first.SendAsync(fixture.Json(HttpMethod.Post,
            $"/api/booking/orders/{order}/cancel", new { }, "cancel-pending-order"));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var replacementHold = await HoldAsync(next, seats);
        await CreateOrderAsync(next, replacementHold, 1, 0, "after-cancel");
        await using var db = fixture.CreateBookingDb();
        var rows = await db.OrderItemSeatAllocations.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, row => row.ReleasedAt is null);
        Assert.Single(rows, row => row.ReleasedAt is not null);
        Assert.Equal(OrderStatus.Expired, (await db.Orders.SingleAsync(o => o.Id == order)).Status);
    }

    [Fact]
    public async Task ActiveSeat_CannotBeAllocatedToAnotherOrderItemInTheSameShow()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        await OrderAsync(seats, 0, null);
        await using var db = fixture.CreateBookingDb();
        var original = await db.OrderItemSeatAllocations.AsNoTracking().SingleAsync();
        var originalItem = await db.OrderItems.AsNoTracking().SingleAsync();
        var item = new OrderItem { Id = Guid.NewGuid(), OrderId = originalItem.OrderId,
            TicketTypeId = originalItem.TicketTypeId, Quantity = 1, UnitPriceMinor = originalItem.UnitPriceMinor };
        db.OrderItems.Add(item);
        db.OrderItemSeatAllocations.Add(new OrderItemSeatAllocation { Id = Guid.NewGuid(), OrderItemId = item.Id,
            TicketOrdinal = 1, ShowId = original.ShowId, InventoryUnitId = original.InventoryUnitId,
            SectionId = original.SectionId, SeatLabel = original.SeatLabel });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<Npgsql.PostgresException>(error.InnerException);
        Assert.Equal("ux_order_item_seat_allocations_active_show_seat", postgres.ConstraintName);
    }

    [Fact]
    public async Task Checkout_RejectsAnInventorySeatOutsideTheCopiedShowSection()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var hold = await HoldAsync(client, seats);
        await using (var inventory = fixture.CreateInventoryDb())
        {
            var seat = await inventory.InventoryUnits.SingleAsync(u => u.Id == seats[0]);
            seat.SeatDefinitionId = Guid.NewGuid();
            await inventory.SaveChangesAsync();
        }
        using var response = await client.SendAsync(fixture.OrderRequest(hold, fixture.ExpectedTotal(1, 0), "foreign-show-map-seat"));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = fixture.CreateBookingDb();
        Assert.Empty(await db.OrderItemSeatAllocations.ToListAsync());
    }

    [Fact]
    public async Task Allocation_FollowsTheSeatOrderTheCustomerPicked_NotIdOrder()
    {
        // Cố tình yêu cầu ngược thứ tự SeatNumber/id để chứng minh thứ tự lựa chọn được giữ.
        var seats = (await fixture.GetFreeSeatIdsAsync(3)).ToArray();
        var picked = new[] { seats[2], seats[0], seats[1] };

        var orderId = await OrderAsync(picked, 0, null);

        await using var db = fixture.CreateBookingDb();
        var allocations = await db.OrderItemSeatAllocations
            .AsNoTracking()
            .Where(a => db.OrderItems.Any(i => i.Id == a.OrderItemId && i.OrderId == orderId))
            .OrderBy(a => a.TicketOrdinal)
            .ToListAsync();

        Assert.Equal(3, allocations.Count);
        Assert.Equal(picked, allocations.Select(a => a.InventoryUnitId));
        Assert.Equal(new[] { 1, 2, 3 }, allocations.Select(a => a.TicketOrdinal));
    }

    [Fact]
    public async Task Allocation_SurvivesHoldItemRemoval_AfterReclaim()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        var orderId = await OrderAsync(seats, 0, null);

        // D10a: allocation trỏ tới order_items chứ không trỏ tới hold_items, nên khi hold bị
        // reclaim và dòng hold_items biến mất thì liên kết ghế–vé vẫn còn nguyên.
        await using (var db = fixture.CreateBookingDb())
            await db.HoldItems.ExecuteDeleteAsync();

        await using var verify = fixture.CreateBookingDb();
        var allocation = await verify.OrderItemSeatAllocations
            .AsNoTracking()
            .SingleAsync(a => verify.OrderItems.Any(i => i.Id == a.OrderItemId && i.OrderId == orderId));
        Assert.Equal(seats[0], allocation.InventoryUnitId);
    }

    [Fact]
    public async Task Allocation_NeverTakesSeatsFromAnotherHold()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(2)).ToArray();

        using var clientA = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var clientB = fixture.CreateClient(BookingPublicApiFixture.ActorB);

        var holdA = await HoldAsync(clientA, new[] { seats[0] });
        var holdB = await HoldAsync(clientB, new[] { seats[1] });

        var orderA = await CreateOrderAsync(clientA, holdA, 1, 0, "seat-a");
        var orderB = await CreateOrderAsync(clientB, holdB, 1, 0, "seat-b");

        await using var db = fixture.CreateBookingDb();
        var rows = await (
            from a in db.OrderItemSeatAllocations.AsNoTracking()
            join i in db.OrderItems.AsNoTracking() on a.OrderItemId equals i.Id
            select new { i.OrderId, a.InventoryUnitId }
        ).ToListAsync();

        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { seats[0] }, rows.Where(r => r.OrderId == orderA).Select(r => r.InventoryUnitId));
        Assert.Equal(new[] { seats[1] }, rows.Where(r => r.OrderId == orderB).Select(r => r.InventoryUnitId));
    }

    [Fact]
    public async Task Allocation_IsNotWrittenForGaTickets()
    {
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();
        var orderId = await OrderAsync([], 3, bucketId);

        await using var db = fixture.CreateBookingDb();
        var item = await db.OrderItems.AsNoTracking().SingleAsync(i => i.OrderId == orderId);
        Assert.Equal(3, item.Quantity);
        Assert.Empty(await db.OrderItemSeatAllocations.AsNoTracking()
            .Where(a => a.OrderItemId == item.Id).ToListAsync());
    }

    [Fact]
    public async Task MixedOrder_AllocatesSeatsOnlyForTheSeatTicketType()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(2)).ToArray();
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();

        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await HoldAsync(client, seats, bucketId, 2);
        var orderId = await CreateOrderAsync(client, holdId, 2, 2, "mixed");

        await using var db = fixture.CreateBookingDb();
        var allocations = await (
            from a in db.OrderItemSeatAllocations.AsNoTracking()
            join i in db.OrderItems.AsNoTracking() on a.OrderItemId equals i.Id
            where i.OrderId == orderId
            orderby a.TicketOrdinal
            select new { a.TicketOrdinal, a.InventoryUnitId, i.Quantity }
        ).ToListAsync();

        Assert.Equal(2, allocations.Count);
        Assert.Equal(seats, allocations.Select(a => a.InventoryUnitId));
        Assert.All(allocations, a => Assert.Equal(2, a.Quantity));
    }

    [Fact]
    public async Task OneSeat_CannotBeAllocatedTwiceWithinOneOrderItem()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        var orderId = await OrderAsync(seats, 0, null);

        await using var db = fixture.CreateBookingDb();
        var item = await db.OrderItems.AsNoTracking().SingleAsync(i => i.OrderId == orderId);

        db.OrderItemSeatAllocations.Add(new OrderItemSeatAllocation
        {
            Id = Guid.NewGuid(),
            OrderItemId = item.Id,
            TicketOrdinal = 2,      // ordinal khác, nhưng CÙNG ghế
            InventoryUnitId = seats[0]
        });

        // Historical orders may share a seat, but one item cannot allocate it twice.
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Checkout_IsRefused_WhenHoldHasNoRecordedSelectionOrder()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await HoldAsync(client, seats);

        // Mô phỏng hold tạo trước migration: dòng ghế không có thứ tự lựa chọn.
        await using (var db = fixture.CreateBookingDb())
        {
            await db.HoldItems
                .Where(i => i.HoldId == holdId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.SelectionOrdinal, (int?)null));
        }

        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-no-ordinal"));

        // Không có căn cứ để biết vé số 1 là ghế nào; sắp xếp id là đoán sai nên từ chối.
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        await using var verify = fixture.CreateBookingDb();
        Assert.Empty(await verify.Orders.AsNoTracking().ToListAsync());
        Assert.Empty(await verify.OrderItemSeatAllocations.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task Allocation_CapturesSeatMetadataThroughCatalogAndInventoryContracts()
    {
        var seats = (await fixture.GetFreeSeatIdsAsync(2)).ToArray();
        var orderId = await OrderAsync(seats, 0, null);

        await using var db = fixture.CreateBookingDb();
        var allocations = await db.OrderItemSeatAllocations.AsNoTracking()
            .Where(a => db.OrderItems.Any(i => i.Id == a.OrderItemId && i.OrderId == orderId))
            .OrderBy(a => a.TicketOrdinal)
            .ToListAsync();

        Assert.Equal(2, allocations.Count);
        Assert.Equal(seats, allocations.Select(a => a.InventoryUnitId));
        Assert.All(allocations, a =>
        {
            Assert.Equal(Guid.Parse(BookingPublicApiFixture.SeatSectionId), a.SectionId);
            Assert.Null(a.MapVersionId);
        });
        // Nhãn ghế lấy từ hàng Inventory qua contract, không suy ra lại từ SeatDefinition.
        await using var inv = fixture.CreateInventoryDb();
        var expectedLabels = await inv.InventoryUnits.AsNoTracking()
            .Where(u => allocations.Select(a => a.InventoryUnitId).Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => $"{u.RowLabel}-{u.SeatNumber}");
        Assert.Equal(
            allocations.Select(a => expectedLabels[a.InventoryUnitId]),
            allocations.Select(a => a.SeatLabel));
    }

    [Fact]
    public async Task Order_IsRefused_WhenShowHasNoShowMap()
    {
        fixture.HasShowMap = false;
        try
        {
            var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
            using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
            var holdId = await HoldAsync(client, seats);

            using var response = await client.SendAsync(
                fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-no-map"));

            // Vé reserved mà không xác định được map version thì không tạo order — dừng trước khi
            // phát vé thiếu snapshot.
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

            await using var db = fixture.CreateBookingDb();
            Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
            Assert.Empty(await db.OrderItemSeatAllocations.AsNoTracking().ToListAsync());
        }
        finally
        {
            fixture.HasShowMap = true;
            fixture.SeatSectionIdOverride = Guid.Parse(BookingPublicApiFixture.SeatSectionId);
        }
    }

    [Fact]
    public async Task Order_IsRefused_WhenReservedSeatHasNoSection()
    {
        fixture.SeatSectionIdOverride = null;
        try
        {
            var seats = (await fixture.GetFreeSeatIdsAsync(1)).ToArray();
            using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
            var holdId = await HoldAsync(client, seats);

            using var response = await client.SendAsync(
                fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-no-section"));

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

            await using var db = fixture.CreateBookingDb();
            Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
            Assert.Empty(await db.OrderItemSeatAllocations.AsNoTracking().ToListAsync());
        }
        finally
        {
            fixture.SeatSectionIdOverride = Guid.Parse(BookingPublicApiFixture.SeatSectionId);
        }
    }
    private async Task<Guid> OrderAsync(Guid[] seats, int gaQuantity, Guid? bucketId)
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await HoldAsync(client, seats, bucketId, gaQuantity);
        return await CreateOrderAsync(client, holdId, seats.Length, gaQuantity, Guid.NewGuid().ToString("N"));
    }

    private async Task<Guid> HoldAsync(HttpClient client, Guid[] seats, Guid? bucketId = null, int gaQuantity = 0)
    {
        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = seats.Select(s => new { inventoryUnitId = s }).ToArray(),
                gaItems = gaQuantity == 0 || bucketId is null
                    ? Array.Empty<object>()
                    : new[] { new { bucketId = bucketId.Value, quantity = gaQuantity } }
            },
            $"hold-{Guid.NewGuid():N}"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadIdAsync(response, "holdId");
    }

    private async Task<Guid> CreateOrderAsync(HttpClient client, Guid holdId, int seats, int ga, string keyHint)
    {
        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(seats, ga), $"order-{keyHint}"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadIdAsync(response, "orderId");
    }

    private static async Task<Guid> ReadIdAsync(HttpResponseMessage response, string property)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty(property).GetGuid();
    }
}
