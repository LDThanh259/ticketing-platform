using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain.Enums;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

[CollectionDefinition("BookingPublicApi", DisableParallelization = true)]
public sealed class BookingPublicApiCollection : ICollectionFixture<BookingPublicApiFixture>;

/// <summary>
/// BOOKING-003..007 — public Booking API trên PostgreSQL thật (không mock handler).
/// Mỗi test reset schema/tồn kho trước khi chạy.
/// </summary>
[Collection("BookingPublicApi")]
public sealed class BookingPublicApiTests(BookingPublicApiFixture fixture) : IAsyncLifetime
{
    public async Task InitializeAsync() => await fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ==================================================================================
    // Tiền tệ của order — luôn do server chụp từ Catalog
    // ==================================================================================

    [Fact]
    public async Task CreateOrder_KeepsTheEventCurrency_ServerSide()
    {
        fixture.Currency = "USD";
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        // Client KHÔNG gửi acceptedCurrency ở đây: số tiền và currency phải hoàn toàn
        // do server quyết định từ Catalog.
        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0, "USD"), "order-usd"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await ReadJsonAsync(response)).RootElement;
        Assert.Equal("USD", body.GetProperty("currency").GetString());
        // 500.000 USD = 50.000.000 cent, không phải 500.000.
        Assert.Equal(50_000_000L, body.GetProperty("amountMinor").GetInt64());

        await using var db = fixture.CreateBookingDb();
        var order = await db.Orders.SingleAsync();
        Assert.Equal("USD", order.Currency);
        Assert.Equal(50_000_000L, order.AmountMinor);
        Assert.All(order.Items, item => Assert.Equal(50_000_000L, item.UnitPriceMinor));
    }

    [Fact]
    public async Task CreateOrder_VndEvent_KeepsTheExistingDongAmount()
    {
        // Dữ liệu VND sẵn có không được dịch một đơn vị nào.
        fixture.Currency = "VND";
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-vnd"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await ReadJsonAsync(response)).RootElement;
        Assert.Equal("VND", body.GetProperty("currency").GetString());
        Assert.Equal(500_000L, body.GetProperty("amountMinor").GetInt64());
    }

    [Fact]
    public async Task CreateOrder_ClientClaimsAnotherCurrency_409_PriceChanged()
    {
        // Client xác nhận nhầm VND trong khi sự kiện bán USD → phải từ chối thay vì ghi
        // currency của client vào order.
        fixture.Currency = "USD";
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0, "USD"), "order-wrong-cur", "VND"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = (await ReadJsonAsync(response)).RootElement;
        Assert.Equal("PRICE_CHANGED", problem.GetProperty("errorCode").GetString());
        // Tổng mới trả về phải mang currency ĐÚNG của sự kiện, không phải của client.
        Assert.Equal("USD", problem.GetProperty("currency").GetString());
        Assert.Equal(50_000_000L, problem.GetProperty("amountMinor").GetInt64());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_ClientConfirmsTheRightCurrency_Proceeds()
    {
        fixture.Currency = "EUR";
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0, "EUR"), "order-ok-cur", "EUR"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("EUR", (await ReadJsonAsync(response)).RootElement.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task ReplayedOrder_ReturnsTheOriginalCurrency_NotTheNewRequest()
    {
        fixture.Currency = "VND";
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var first = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-replay"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var orderId = (await ReadJsonAsync(first)).RootElement.GetProperty("orderId").GetGuid();

        // Lần retry dùng LẠI ĐÚNG payload và key (đổi payload dưới cùng key là
        // IDEMPOTENCY_KEY_REUSED theo hợp đồng). Trong lúc đó Catalog đã đổi sang USD:
        // replay phải trả lại đơn cũ nguyên vẹn chứ không được định giá lại.
        fixture.Currency = "USD";
        using var replay = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-replay"));

        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var body = (await ReadJsonAsync(replay)).RootElement;
        Assert.Equal(orderId, body.GetProperty("orderId").GetGuid());
        Assert.Equal("VND", body.GetProperty("currency").GetString());
        Assert.Equal(500_000L, body.GetProperty("amountMinor").GetInt64());
    }

    // ==================================================================================
    // POST /api/booking/holds
    // ==================================================================================

    [Fact]
    public async Task CreateHold_SeatsAndGa_201_WithHoldIdentity()
    {
        var (u1, u2, bucketId) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u1 }, new { inventoryUnitId = u2 } },
                gaItems = new[] { new { bucketId, quantity = 2 } }
            },
            "key-create-1"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var body = await ReadJsonAsync(response);
        var holdId = body.RootElement.GetProperty("holdId").GetGuid();
        Assert.NotEqual(Guid.Empty, holdId);
        Assert.NotNull(response.Headers.Location);
        Assert.EndsWith($"/api/booking/holds/{holdId}", response.Headers.Location!.ToString());
        Assert.True(body.RootElement.GetProperty("expiresAt").GetDateTime() > body.RootElement.GetProperty("serverTime").GetDateTime());

        await using var db = fixture.CreateBookingDb();
        var hold = await db.Holds.Include(h => h.Items).AsNoTracking().SingleAsync(h => h.Id == holdId);
        Assert.Equal(BookingPublicApiFixture.ActorA, hold.ActorId);
        Assert.Equal(3, hold.Items.Count);
        Assert.Equal(InventoryUnitStatus.Held, await fixture.ReadSeatStatusAsync(u1));
        Assert.Equal(2, await fixture.ReadBucketHeldAsync(bucketId));
    }

    [Fact]
    public async Task CreateHold_MissingIdempotencyKey_400()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_ERROR", (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task CreateHold_EmptySelection_400()
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = Array.Empty<object>(), gaItems = Array.Empty<object>() },
            "key-empty"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateHold_Replica_200_SameHoldAndSameExpiresAt()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-replay"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await ReadJsonAsync(first);

        using var second = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-replay"));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondBody = await ReadJsonAsync(second);
        Assert.Equal(firstBody.RootElement.GetProperty("holdId").GetGuid(), secondBody.RootElement.GetProperty("holdId").GetGuid());
        // Replay phải trả ĐÚNG deadline của hold, không phải mốc retention 24h của idempotency record.
        Assert.Equal(
            firstBody.RootElement.GetProperty("expiresAt").GetDateTime().ToUniversalTime(),
            secondBody.RootElement.GetProperty("expiresAt").GetDateTime().ToUniversalTime());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Holds.CountAsync());
    }

    [Fact]
    public async Task CreateHold_Replay_ReorderedSelection_StillReplays()
    {
        var (u1, u2, bucketId) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u1 }, new { inventoryUnitId = u2 } },
                gaItems = new[] { new { bucketId, quantity = 2 } }
            },
            "key-order"));
        var firstBody = await ReadJsonAsync(first);

        // Cùng lựa chọn nhưng đảo thứ tự ghế — fingerprint phải canonical nên vẫn replay.
        using var second = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u2 }, new { inventoryUnitId = u1 } },
                gaItems = new[] { new { bucketId, quantity = 2 } }
            },
            "key-order"));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(
            firstBody.RootElement.GetProperty("holdId").GetGuid(),
            (await ReadJsonAsync(second)).RootElement.GetProperty("holdId").GetGuid());
    }

    [Fact]
    public async Task CreateHold_SameKeyDifferentRequest_409_IdempotencyKeyReused()
    {
        var (u1, u2, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-conflict"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var second = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u2 } } },
            "key-conflict"));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = await ReadJsonAsync(second);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", problem.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(5005, problem.RootElement.GetProperty("code").GetInt32());
        Assert.Equal(InventoryUnitStatus.Available, await fixture.ReadSeatStatusAsync(u2));
    }

    [Fact]
    public async Task CreateHold_ConcurrentSameKey_CreatesExactlyOneHold()
    {
        var (u1, u2, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var a = fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u1 }, new { inventoryUnitId = u2 } }
            },
            "key-race");
        using var b = fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u1 }, new { inventoryUnitId = u2 } }
            },
            "key-race");

        var responses = await Task.WhenAll(client.SendAsync(a), client.SendAsync(b));

        // 201 (tạo mới) + 200 (replay sau khi request đầu commit) hoặc 409 retryable —
        // cả hai đều không được tạo ra hold thứ hai.
        Assert.All(responses, r => Assert.True(
            r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.Conflict,
            $"unexpected status {r.StatusCode}"));

        var created = responses.Count(r => r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK);
        Assert.True(created >= 1, "at least one request must create the hold");

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Holds.CountAsync());
        await using var inv = fixture.CreateInventoryDb();
        Assert.Equal(
            2,
            await inv.InventoryUnits.CountAsync(u => new[] { u1, u2 }.Contains(u.Id) && u.Status == InventoryUnitStatus.Held));
    }

    [Fact]
    public async Task CreateHold_ExpiredIdempotencyRecord_KeyIsReusable_NotReplay()
    {
        var (u1, u2, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-expired"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstHold = (await ReadJsonAsync(first)).RootElement.GetProperty("holdId").GetGuid();

        // Bản ghi vượt retention 24h: key phải được giải phóng, không replay hold cũ.
        await fixture.AgeIdempotencyRecordAsync(
            BookingPublicApiFixture.CreateHoldScope, DateTime.UtcNow.AddMinutes(-1));
        await ExpireHoldAsync(firstHold, DateTime.UtcNow.AddMinutes(-1));

        using var second = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u2 } } },
            "key-expired"));

        // Tạo mới (201), KHÔNG phải replay (200) và KHÔNG phải IDEMPOTENCY_KEY_REUSED (409).
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondHold = (await ReadJsonAsync(second)).RootElement.GetProperty("holdId").GetGuid();
        Assert.NotEqual(firstHold, secondHold);

        // Unique (Scope,ActorId,KeyHash) phải vẫn giữ được: bản ghi cũ đã bị xoá,
        // bản ghi mới thay thế đúng một dòng.
        Assert.Equal(1, await fixture.CountIdempotencyRecordsAsync(BookingPublicApiFixture.CreateHoldScope));
    }

    [Fact]
    public async Task CreateOrder_ExpiredIdempotencyRecord_KeyIsReusable_NotConflict()
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var seats = await fixture.GetFreeSeatIdsAsync(2);

        var firstHold = await CreateHoldAsync(seats[0], null, 0);
        using var first = await client.SendAsync(
            fixture.OrderRequest(firstHold, fixture.ExpectedTotal(1, 0), "order-expired"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstOrder = (await ReadJsonAsync(first)).RootElement.GetProperty("orderId").GetGuid();
        await ExpireHoldAsync(firstHold, DateTime.UtcNow.AddMinutes(-1));

        await fixture.AgeIdempotencyRecordAsync(
            BookingPublicApiFixture.CreateOrderScope, DateTime.UtcNow.AddMinutes(-1));

        // Cùng key, payload KHÁC: trước fix sẽ 409 IDEMPOTENCY_KEY_REUSED vĩnh viễn.
        var secondHold = await CreateHoldAsync(seats[1], null, 0);
        using var second = await client.SendAsync(
            fixture.OrderRequest(secondHold, fixture.ExpectedTotal(1, 0), "order-expired"));

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.NotEqual(firstOrder, (await ReadJsonAsync(second)).RootElement.GetProperty("orderId").GetGuid());
        Assert.Equal(1, await fixture.CountIdempotencyRecordsAsync(BookingPublicApiFixture.CreateOrderScope));
    }

    [Fact]
    public async Task CreateHold_NotExpiredIdempotencyRecord_StillReplays()
    {
        // Bảo vệ hành vi hiện hữu: chỉ bản ghi QUÁ retention mới bị bỏ qua.
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-fresh"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        await fixture.AgeIdempotencyRecordAsync(
            BookingPublicApiFixture.CreateHoldScope, DateTime.UtcNow.AddHours(23));

        using var second = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-fresh"));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).RootElement.GetProperty("holdId").GetGuid(),
            (await ReadJsonAsync(second)).RootElement.GetProperty("holdId").GetGuid());
    }

    [Fact]
    public async Task CreateHold_RetryAfterSalesStateChanged_StillReplays()
    {
        // Kịch bản: attempt đầu đã tạo hold nhưng client mất response. Giữa hai lần gọi
        // show ngừng bán. Retry CÙNG key phải replay hold cũ, không được trả 409 —
        // nếu không client không biết inventory đã bị giữ.
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        HttpRequestMessage Attempt() => fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-retry-after-close");

        using var first = await client.SendAsync(Attempt());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstHold = (await ReadJsonAsync(first)).RootElement.GetProperty("holdId").GetGuid();

        fixture.SeatIsActive = false;
        fixture.ShowIsSubscribable = false;

        using var retry = await client.SendAsync(Attempt());

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var body = await ReadJsonAsync(retry);
        Assert.Equal(firstHold, body.RootElement.GetProperty("holdId").GetGuid());

        // Không tạo hold thứ hai và vẫn giữ ghế.
        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Holds.CountAsync());
        Assert.Equal(InventoryUnitStatus.Held, await fixture.ReadSeatStatusAsync(u1));
    }

    [Fact]
    public async Task CreateHold_SalesStateClosed_NewKeyStillRejected()
    {
        // Bổ sung cho test trên: đóng bán thì key MỚI vẫn phải bị chặn — replay chỉ áp
        // cho key đã tạo hold, không biến kiểm tra trạng thái bán thành vô hiệu.
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        fixture.ShowIsSubscribable = false;

        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-fresh-closed"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "TICKET_TYPE_NOT_ACTIVE",
            (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());

        // Bản ghi Processing phải rollback, không chặn key này về sau.
        Assert.Equal(0, await fixture.CountIdempotencyRecordsAsync(BookingPublicApiFixture.CreateHoldScope));
    }

    [Fact]
    public async Task ListOrders_HugePage_DoesNotOverflow_500()
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        await CreateOrderForClientAsync(client, "overflow-seed");

        // (int.MaxValue - 1) * 100 tràn int nếu tính offset bằng int.
        foreach (var page in new[] { "2147483647", "2147483646" })
        {
            using var response = await client.GetAsync($"/api/booking/orders?page={page}&pageSize=100");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await ReadJsonAsync(response);
            Assert.Equal(0, body.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(1, body.RootElement.GetProperty("totalCount").GetInt32());
        }

        // Vượt khỏi int: endpoint phải trả 400 rõ ràng thay vì lỗi bind thành exception.
        using var tooBig = await client.GetAsync("/api/booking/orders?page=99999999999");
        Assert.True(
            tooBig.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.OK,
            $"unexpected status {tooBig.StatusCode}");
    }

    [Fact]
    public async Task CreateHold_InventoryUnavailable_409_AndNoHoldCreated()
    {
        var (u1, u2, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var otherActor = fixture.CreateClient(BookingPublicApiFixture.ActorB);

        using var holder = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-holder"));
        Assert.Equal(HttpStatusCode.Created, holder.StatusCode);

        using var response = await otherActor.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u1 }, new { inventoryUnitId = u2 } }
            },
            "key-unavailable"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("INVENTORY_UNAVAILABLE", problem.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(5004, problem.RootElement.GetProperty("code").GetInt32());
        // Kết quả chắc chắn: all-or-nothing nên u2 phải vẫn Available, không giữ sót.
        Assert.Equal(InventoryUnitStatus.Available, await fixture.ReadSeatStatusAsync(u2));

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Holds.CountAsync());
    }

    [Fact]
    public async Task CreateHold_ActorComesFromSession_BodyCannotOverrideIt()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = u1 } },
                actorId = BookingPublicApiFixture.ActorB,
                userId = BookingPublicApiFixture.ActorB,
                buyer = new { fullName = "Spoof", email = "spoof@example.test" }
            },
            "key-actor"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var holdId = (await ReadJsonAsync(response)).RootElement.GetProperty("holdId").GetGuid();

        await using var db = fixture.CreateBookingDb();
        var hold = await db.Holds.AsNoTracking().SingleAsync(h => h.Id == holdId);
        Assert.Equal(BookingPublicApiFixture.ActorA, hold.ActorId);

        // Response không hề có actorId/userId/buyer.
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("actorId", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(BookingPublicApiFixture.ActorB.ToString(), raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateHold_WithoutSession_401()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var anonymous = fixture.Client; // không gắn header actor

        using var response = await anonymous.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = u1 } } },
            "key-anon"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ==================================================================================
    // GET / DELETE /api/booking/holds/{id}
    // ==================================================================================

    [Fact]
    public async Task GetHold_Owner_200_WithEffectiveStatusAndItems()
    {
        var (u1, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, bucketId, 2);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.GetAsync($"/api/booking/holds/{holdId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await ReadJsonAsync(response);
        Assert.Equal(holdId, body.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(Guid.Parse(BookingPublicApiFixture.ShowId), body.RootElement.GetProperty("showId").GetGuid());
        Assert.Equal("Active", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("Active", body.RootElement.GetProperty("effectiveStatus").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("items").GetArrayLength());

        var expiresAt = body.RootElement.GetProperty("expiresAt").GetDateTime().ToUniversalTime();
        var serverTime = body.RootElement.GetProperty("serverTime").GetDateTime().ToUniversalTime();
        Assert.True(expiresAt > serverTime);

        // GET không được gia hạn hold.
        await using var db = fixture.CreateBookingDb();
        Assert.Equal(expiresAt, (await db.Holds.AsNoTracking().SingleAsync(h => h.Id == holdId)).ExpiresAt);
    }

    [Fact]
    public async Task GetHold_ExpiredDeadline_ReportsEffectiveStatusExpired()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        await ExpireHoldAsync(holdId, DateTime.UtcNow.AddMinutes(-1));
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.GetAsync($"/api/booking/holds/{holdId}");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Active", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("Expired", body.RootElement.GetProperty("effectiveStatus").GetString());
    }

    [Fact]
    public async Task GetHold_ForeignOwner_404_IdenticalToMissing()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);

        using var foreign = fixture.CreateClient(BookingPublicApiFixture.ActorB);
        using var foreignResponse = await foreign.GetAsync($"/api/booking/holds/{holdId}");
        using var missingResponse = await foreign.GetAsync($"/api/booking/holds/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);

        // Body/message phải không phân biệt được — không rò sự tồn tại của tài nguyên.
        var foreignBody = await ReadJsonAsync(foreignResponse);
        var missingBody = await ReadJsonAsync(missingResponse);
        Assert.Equal(
            missingBody.RootElement.GetProperty("message").GetString(),
            foreignBody.RootElement.GetProperty("message").GetString());
        Assert.Equal(
            missingBody.RootElement.GetProperty("detail").GetString(),
            foreignBody.RootElement.GetProperty("detail").GetString());
        Assert.Equal(
            missingBody.RootElement.GetProperty("errorCode").GetString(),
            foreignBody.RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task DeleteHold_Active_ReleasesInventoryOnce()
    {
        var (u1, u2, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, bucketId, 3);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.DeleteAsync($"/api/booking/holds/{holdId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", (await ReadJsonAsync(response)).RootElement.GetProperty("status").GetString());

        Assert.Equal(InventoryUnitStatus.Available, await fixture.ReadSeatStatusAsync(u1));
        Assert.Equal(0, await fixture.ReadBucketHeldAsync(bucketId));
        Assert.Equal(HoldStatus.Cancelled, await fixture.ReadHoldStatusAsync(holdId));
    }

    [Fact]
    public async Task DeleteHold_Repeated_DoesNotReleaseTwice()
    {
        var (u1, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, bucketId, 3);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.DeleteAsync($"/api/booking/holds/{holdId}");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Chỉ 1 bucket hold row, release đúng 1 lần.
        Assert.Equal(1, await fixture.CountReleasedGaHoldsAsync(holdId));

        // Hủy lần 2 và 3 vẫn 200, không đụng inventory.
        using var second = await client.DeleteAsync($"/api/booking/holds/{holdId}");
        using var third = await client.DeleteAsync($"/api/booking/holds/{holdId}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        Assert.Equal("Cancelled", (await ReadJsonAsync(third)).RootElement.GetProperty("status").GetString());

        Assert.Equal(1, await fixture.CountReleasedGaHoldsAsync(holdId));
        Assert.Equal(0, await fixture.ReadBucketHeldAsync(bucketId));
    }

    [Fact]
    public async Task DeleteHold_ExpiredDeadline_MarksTerminal_WithoutReleasing()
    {
        var (u1, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, bucketId, 3);
        await ExpireHoldAsync(holdId, DateTime.UtcNow.AddMinutes(-1));
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.DeleteAsync($"/api/booking/holds/{holdId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Expired", (await ReadJsonAsync(response)).RootElement.GetProperty("status").GetString());
        Assert.Equal(HoldStatus.Expired, await fixture.ReadHoldStatusAsync(holdId));

        // Không release ở đây — expiry sweep sở hữu việc đó, release thêm là bán quá số.
        Assert.Equal(0, await fixture.CountReleasedGaHoldsAsync(holdId));
        Assert.Equal(3, await fixture.ReadBucketHeldAsync(bucketId));
        Assert.Equal(InventoryUnitStatus.Held, await fixture.ReadSeatStatusAsync(u1));
    }

    [Fact]
    public async Task CreateHold_WhenAnOrderIsPending_ReturnsClearPendingOrderConflict()
    {
        var (seatId, otherSeatId, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(seatId, null, 0);
        using var orderResponse = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "pending-order-blocks-second-hold"));
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);

        using var nextHold = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = otherSeatId } } },
            "pending-order-second-hold"));

        Assert.Equal(HttpStatusCode.Conflict, nextHold.StatusCode);
        var problem = await ReadJsonAsync(nextHold);
        Assert.Equal("PENDING_ORDER_EXISTS", problem.RootElement.GetProperty("errorCode").GetString());
        Assert.Contains("wait for it to expire", problem.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task CreateHold_ReclaimsExpiredSeatBeforeExpiryWorkerRuns()
    {
        var (seatId, _, _) = await fixture.GetSeedIdsAsync();
        var oldHoldId = await CreateHoldAsync(seatId, null, 0);
        await ExpireHoldAsync(oldHoldId, DateTime.UtcNow.AddMinutes(-1));
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = seatId } } },
            "key-reclaim-expired-seat"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var newHoldId = (await ReadJsonAsync(response)).RootElement.GetProperty("holdId").GetGuid();
        await using var inventoryDb = fixture.CreateInventoryDb();
        var unit = await inventoryDb.InventoryUnits.SingleAsync(unit => unit.Id == seatId);
        Assert.Equal(InventoryUnitStatus.Held, unit.Status);
        Assert.Equal(newHoldId, unit.ActiveHoldId);
        Assert.NotEqual(oldHoldId, newHoldId);
    }

    [Fact]
    public async Task DeleteHold_RacingExpirySweep_ReleasesInventoryOnlyOnce()
    {
        var (seatId, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(seatId, bucketId, 3);
        await ExpireHoldAsync(holdId, DateTime.UtcNow.AddMinutes(-1));
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        var cancelTask = client.DeleteAsync($"/api/booking/holds/{holdId}");
        var sweepTask = Task.Run(async () =>
        {
            await using var inventoryDb = fixture.CreateInventoryDb();
            var service = new InventoryReservationService(inventoryDb, new NullAvailabilityNotifier());
            var now = DateTime.UtcNow;
            var seatReleases = await service.ReleaseExpiredBatchAsync(500, now, CancellationToken.None);
            var gaReleases = await service.ReleaseExpiredGaBatchAsync(500, now, CancellationToken.None);
            return (seatReleases, gaReleases);
        });

        using var response = await cancelTask;
        var (seatReleases, gaReleases) = await sweepTask;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Expired", (await ReadJsonAsync(response)).RootElement.GetProperty("status").GetString());
        Assert.Equal(1, seatReleases);
        Assert.Equal(1, gaReleases);
        Assert.Equal(InventoryUnitStatus.Available, await fixture.ReadSeatStatusAsync(seatId));
        Assert.Equal(0, await fixture.ReadBucketHeldAsync(bucketId));
        Assert.Equal(1, await fixture.CountReleasedGaHoldsAsync(holdId));
    }

    [Fact]
    public async Task DeleteHold_ExpiredPendingOrder_ExpiresOrderAndHold_WithoutFalseConflict()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(u1, null, 0);
        using (var order = await client.SendAsync(
                   fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-expired-hold")))
            Assert.Equal(HttpStatusCode.Created, order.StatusCode);

        await ExpireHoldAsync(holdId, DateTime.UtcNow.AddMinutes(-1));
        using var response = await client.DeleteAsync($"/api/booking/holds/{holdId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Expired", (await ReadJsonAsync(response)).RootElement.GetProperty("status").GetString());
        Assert.Equal(HoldStatus.Expired, await fixture.ReadHoldStatusAsync(holdId));
        await using var db = fixture.CreateBookingDb();
        var expiredOrder = await db.Orders.SingleAsync(o => o.HoldId == holdId);
        Assert.Equal(OrderStatus.Expired, expiredOrder.Status);
    }

    [Fact]
    public async Task DeleteHold_ForeignOwner_404_AndHoldStaysActive()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var foreign = fixture.CreateClient(BookingPublicApiFixture.ActorB);

        using var response = await foreign.DeleteAsync($"/api/booking/holds/{holdId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HoldStatus.Active, await fixture.ReadHoldStatusAsync(holdId));
        Assert.Equal(InventoryUnitStatus.Held, await fixture.ReadSeatStatusAsync(u1));
    }

    [Fact]
    public async Task DeleteHold_AfterOrderCreated_409_OrderAlreadyCreated()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var created = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-then-cancel"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var response = await client.DeleteAsync($"/api/booking/holds/{holdId}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ORDER_ALREADY_CREATED", (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task HoldResponses_NeverContainBuyerOrPaymentData()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.GetAsync($"/api/booking/holds/{holdId}");
        var raw = await response.Content.ReadAsStringAsync();

        foreach (var forbidden in new[]
                 {
                     "actorId", "userId", "idempotencyKey", "fullName", "email", "phone",
                     "buyer", "card", "gateway", "token", "signature", "secret", "providerReference"
                 })
        {
            Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ==================================================================================
    // POST /api/booking/orders
    // ==================================================================================

    [Fact]
    public async Task CreateOrder_201_ServerAuthoritativePrice()
    {
        var (u1, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, bucketId, 2);
        var expected = fixture.ExpectedTotal(1, 2);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(holdId, expected, "order-1"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var body = await ReadJsonAsync(response);
        Assert.Equal(holdId, body.RootElement.GetProperty("holdId").GetGuid());
        Assert.Equal("PendingPayment", body.RootElement.GetProperty("status").GetString());
        Assert.Equal(expected, body.RootElement.GetProperty("amountMinor").GetInt64());
        Assert.Equal("VND", body.RootElement.GetProperty("currency").GetString());
        Assert.Equal(Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444"), body.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal(Guid.Parse(BookingPublicApiFixture.ShowId), body.RootElement.GetProperty("showId").GetGuid());
        Assert.Equal(new DateTime(2027, 5, 1, 21, 30, 0, DateTimeKind.Utc), body.RootElement.GetProperty("showEndAt").GetDateTime());
        Assert.Equal("Snapshot Event", body.RootElement.GetProperty("eventName").GetString());
        Assert.Equal(new DateTime(2027, 5, 1, 18, 30, 0, DateTimeKind.Utc),
            body.RootElement.GetProperty("showStartAt").GetDateTime());
        Assert.Equal("Snapshot Venue", body.RootElement.GetProperty("venueName").GetString());
        Assert.Equal("1 Test Street, Hà Nội", body.RootElement.GetProperty("venueAddress").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("items").GetArrayLength());

        var items = body.RootElement.GetProperty("items");
        await using var db = fixture.CreateBookingDb();
        var savedItems = await db.OrderItems.AsNoTracking().ToListAsync();
        foreach (var item in items.EnumerateArray())
            Assert.Equal(savedItems.Single(saved => saved.TicketTypeId == item.GetProperty("ticketTypeId").GetGuid()).Id,
                item.GetProperty("orderItemId").GetGuid());
        var reserved = items.EnumerateArray().Single(item => item.GetProperty("quantity").GetInt32() == 1);
        var seats = reserved.GetProperty("seats");
        Assert.Equal(1, seats.GetArrayLength());
        Assert.Equal(u1, seats[0].GetProperty("inventoryUnitId").GetGuid());
        Assert.Equal(1, seats[0].GetProperty("ticketOrdinal").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(seats[0].GetProperty("seatLabel").GetString()));
        Assert.Empty(items.EnumerateArray().Single(item => item.GetProperty("quantity").GetInt32() == 2).GetProperty("seats").EnumerateArray());
        using var restored = await client.GetAsync($"/api/booking/orders/{body.RootElement.GetProperty("orderId").GetGuid()}");
        var restoredItems = (await ReadJsonAsync(restored)).RootElement.GetProperty("items");
        Assert.Equal(items.GetRawText(), restoredItems.GetRawText());
        Assert.Equal(BookingPublicApiFixture.SeatPrice, Single(items, "unitPriceMinor", 1));
        Assert.Equal(BookingPublicApiFixture.GaPrice, Single(items, "unitPriceMinor", 2));
        Assert.Equal("VIP Seat", items.EnumerateArray()
            .Single(item => item.GetProperty("quantity").GetInt32() == 1)
            .GetProperty("ticketTypeName").GetString());
        Assert.Equal("GA", items.EnumerateArray()
            .Single(item => item.GetProperty("quantity").GetInt32() == 2)
            .GetProperty("ticketTypeName").GetString());
    }

    [Fact]
    public async Task CreateOrder_Response_HasNoBuyerPiiOrPaymentSecrets()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-pii"));
        var raw = await response.Content.ReadAsStringAsync();

        foreach (var forbidden in new[]
                 {
                     "fullName", "email", "phone", "buyerFullName", "buyerEmail", "buyerPhone", "termsVersion", "actorId",
                     "gateway", "token", "signature", "secret", "providerReference", "idempotencyKey"
                 })
        {
            Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("buyer@example.test", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateOrder_PriceChanged_409_WithNewTotal()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        fixture.SeatPriceOverride = 600_000;
        using var response = await client.SendAsync(fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-price"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("PRICE_CHANGED", problem.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(5003, problem.RootElement.GetProperty("code").GetInt32());
        // Tổng mới phải được trả về để client hiển thị lại cho khách xác nhận.
        Assert.Equal(600_000, problem.RootElement.GetProperty("amountMinor").GetInt64());
        Assert.Equal("VND", problem.RootElement.GetProperty("currency").GetString());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_HoldExpired_409_HoldExpired()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        await ExpireHoldAsync(holdId, DateTime.UtcNow.AddMinutes(-1));
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-expired"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("HOLD_EXPIRED", (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_ShowCancelledAfterHold_409_NoOrderCreated()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        fixture.ShowIsSubscribable = false;
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), "order-show-cancelled"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("TICKET_TYPE_NOT_ACTIVE",
            (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());
        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_TicketTypeClosedAfterHold_409_NoOrderCreated()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        fixture.SeatIsActive = false;
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), "order-ticket-closed"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("TICKET_TYPE_NOT_ACTIVE",
            (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());
        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_ForeignHold_404_NoOrderCreated()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var foreign = fixture.CreateClient(BookingPublicApiFixture.ActorB);

        using var response = await foreign.SendAsync(fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-foreign"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Theory]
    [InlineData(null, "buyer@example.test", "0900123456", true, "v1", 500000)]
    [InlineData("Buyer Name", "not-an-email", "0900123456", true, "v1", 500000)]
    [InlineData("Buyer Name", "buyer@example.test", "123", true, "v1", 500000)]
    [InlineData("Buyer Name", "buyer@example.test", "0900123456", false, "v1", 500000)]
    [InlineData("Buyer Name", "buyer@example.test", "0900123456", true, "", 500000)]
    [InlineData("Buyer Name", "buyer@example.test", "0900123456", true, "v1", -1)]
    public async Task CreateOrder_InvalidBuyerOrTerms_400_AndNoOrderCreated(
        string? fullName, string email, string phone, bool termsAccepted, string termsVersion, long acceptedTotal)
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);

        using var response = await fixture.CreateClient(BookingPublicApiFixture.ActorA).SendAsync(
            fixture.RawOrderRequest(
                holdId, acceptedTotal, $"order-invalid-{Guid.NewGuid()}",
                fullName, email, phone, termsAccepted, termsVersion));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1001, (await ReadJsonAsync(response)).RootElement.GetProperty("code").GetInt32());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_Replay_200_SameOrder_NoDuplicate()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        var total = fixture.ExpectedTotal(1, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.OrderRequest(holdId, total, "order-replay"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await ReadJsonAsync(first);

        using var second = await client.SendAsync(fixture.OrderRequest(holdId, total, "order-replay"));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondBody = await ReadJsonAsync(second);
        Assert.Equal(
            firstBody.RootElement.GetProperty("orderId").GetGuid(),
            secondBody.RootElement.GetProperty("orderId").GetGuid());
        Assert.Equal(
            firstBody.RootElement.GetProperty("amountMinor").GetInt64(),
            secondBody.RootElement.GetProperty("amountMinor").GetInt64());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task FeeQuote_ReturnsBuyerTotalAndActivePolicyVersion()
    {
        var (seatId, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(seatId, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.GetAsync($"/api/booking/holds/{holdId}/quote");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quote = (await ReadJsonAsync(response)).RootElement;
        Assert.Equal(fixture.ExpectedTotal(1, 0), quote.GetProperty("ticketSubtotalMinor").GetInt64());
        Assert.Equal(fixture.ExpectedTotal(1, 0), quote.GetProperty("buyerTotalMinor").GetInt64());
        Assert.Equal(BookingPublicApiFixture.TestFeePolicyVersion, quote.GetProperty("feePolicyVersion").GetInt32());
        Assert.Equal("Organizer", quote.GetProperty("feeBearer").GetString());
    }

    [Fact]
    public async Task FeeQuote_FailsClosedWhenActivePolicyDoesNotSupportCurrency()
    {
        var (seatId, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(seatId, null, 0);
        await using (var db = fixture.CreateBookingDb())
        {
            var policy = await db.FeePolicies.SingleAsync(row => row.Status == FeePolicyStatus.Active);
            policy.CurrencyCodesJson = "[]";
            await db.SaveChangesAsync();
        }
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.GetAsync($"/api/booking/holds/{holdId}/quote");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("FEE_POLICY_UNAVAILABLE", (await ReadJsonAsync(response)).RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task CreateOrder_ChangedPolicyVersion_ReturnsNewBreakdownForConfirmation()
    {
        var (seatId, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(seatId, null, 0);
        await fixture.ReplaceActiveTestFeePolicyAsync(2, 5_000);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), "order-policy-price-changed"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = (await ReadJsonAsync(response)).RootElement;
        Assert.Equal("PRICE_CHANGED", body.GetProperty("errorCode").GetString());
        Assert.Equal(5_000, body.GetProperty("platformFeeMinor").GetInt64());
        Assert.Equal(fixture.ExpectedTotal(1, 0), body.GetProperty("buyerTotalMinor").GetInt64());
        Assert.Equal(2, body.GetProperty("feePolicyVersion").GetInt32());
    }

    [Fact]
    public async Task ExistingOrder_KeepsFinancialSnapshotAfterPolicyIsReplaced()
    {
        var (seatId, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(seatId, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var response = await client.SendAsync(fixture.OrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), "order-policy-snapshot"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var orderId = (await ReadJsonAsync(response)).RootElement.GetProperty("orderId").GetGuid();

        await fixture.ReplaceActiveTestFeePolicyAsync(2, 5_000);

        await using var db = fixture.CreateBookingDb();
        var order = await db.Orders.AsNoTracking().SingleAsync(row => row.Id == orderId);
        Assert.Equal(BookingPublicApiFixture.TestFeePolicyVersion, order.FeePolicyVersion);
        Assert.Equal(0, order.PlatformFeeMinor);
        Assert.Equal(fixture.ExpectedTotal(1, 0), order.TicketSubtotalMinor);
        Assert.Equal(fixture.ExpectedTotal(1, 0), order.BuyerTotalMinor);
    }

    [Fact]
    public async Task CreateOrder_SameKeyDifferentRequest_409_IdempotencyKeyReused()
    {
        var (u1, u2, _) = await fixture.GetSeedIdsAsync();
        var holdA = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var total = fixture.ExpectedTotal(1, 0);

        using var first = await client.SendAsync(fixture.OrderRequest(holdA, total, "order-key"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // The first order still owns a live hold until payment completes. Expire it
        // to make room for the distinct request under the one-live-hold limit.
        await ExpireHoldAsync(holdA, DateTime.UtcNow.AddMinutes(-1));
        var holdB = await CreateHoldAsync(u2, null, 0);
        using var second = await client.SendAsync(fixture.OrderRequest(holdB, total, "order-key"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(
            "IDEMPOTENCY_KEY_REUSED",
            (await ReadJsonAsync(second)).RootElement.GetProperty("errorCode").GetString());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_DuplicateHold_409_OrderAlreadyCreated()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        var total = fixture.ExpectedTotal(1, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var first = await client.SendAsync(fixture.OrderRequest(holdId, total, "order-dup-1"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // Key khác nhưng vẫn cùng hold — UNIQUE orders.HoldId phải chặn.
        using var second = await client.SendAsync(fixture.OrderRequest(holdId, total, "order-dup-2"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(
            "ORDER_ALREADY_CREATED",
            (await ReadJsonAsync(second)).RootElement.GetProperty("errorCode").GetString());

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_ConcurrentSameHold_OnlyOneOrder()
    {
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        var total = fixture.ExpectedTotal(1, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        var responses = await Task.WhenAll(
            client.SendAsync(fixture.OrderRequest(holdId, total, $"order-race-a")),
            client.SendAsync(fixture.OrderRequest(holdId, total, $"order-race-b")));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses, r => Assert.True(
            r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            $"unexpected status {r.StatusCode}"));

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task CreateOrder_DoesNotCallPaymentGateway()
    {
        // Endpoint không nhận IPaymentProvider/IPaymentSettlementService trong DI của nó;
        // xác nhận bằng cách chỉ đăng ký Booking + Inventory và vẫn checkout được.
        var (u1, _, _) = await fixture.GetSeedIdsAsync();
        var holdId = await CreateHoldAsync(u1, null, 0);
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);

        using var response = await client.SendAsync(fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), "order-no-gateway"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var db = fixture.CreateBookingDb();
        var order = await db.Orders.AsNoTracking().SingleAsync();
        // Order chỉ ở PendingPayment — Payment module mới là chủ sở hữu Paid.
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Null(order.PaidAt);
    }

    // ==================================================================================
    // GET /api/booking/orders
    // ==================================================================================

    [Fact]
    public async Task ListOrders_ScopedToActor_BeforePaging()
    {
        using var clientA = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var clientB = fixture.CreateClient(BookingPublicApiFixture.ActorB);

        for (var i = 0; i < 3; i++)
        {
            var orderId = await CreateOrderForClientAsync(clientA, $"list-a-{i}", seatIndex: i);
            await ExpireOrderHoldAsync(orderId);
        }

        var foreignSeats = await fixture.GetFreeSeatIdsAsync(5);
        using var foreignClient = fixture.CreateClient(BookingPublicApiFixture.ActorB);
        var firstForeignOrder = await CreateOrderOnSeatAsync(foreignClient, foreignSeats[3], "list-b-1");
        await ExpireOrderHoldAsync(firstForeignOrder);
        var secondForeignOrder = await CreateOrderOnSeatAsync(foreignClient, foreignSeats[4], "list-b-2");
        await ExpireOrderHoldAsync(secondForeignOrder);

        using var response = await clientA.GetAsync("/api/booking/orders?page=1&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);

        // totalCount chỉ đếm trong scope của actor, không lộ tổng của cả hệ thống.
        Assert.Equal(3, body.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, body.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("items").GetArrayLength());

        using var bResponse = await clientB.GetAsync("/api/booking/orders?page=1&pageSize=100");
        var bBody = await ReadJsonAsync(bResponse);
        Assert.Equal(2, bBody.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("?page=0&pageSize=0", 1, 20)]
    [InlineData("?page=-5&pageSize=-1", 1, 20)]
    [InlineData("?pageSize=1000", 1, 100)]
    [InlineData("?pageSize=1", 1, 1)]
    public async Task ListOrders_ClampsPagingBoundaries(string query, int expectedPage, int expectedPageSize)
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        await CreateOrderForClientAsync(client, "page-seed");

        using var response = await client.GetAsync($"/api/booking/orders{query}");
        var body = await ReadJsonAsync(response);

        Assert.Equal(expectedPage, body.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(expectedPageSize, body.RootElement.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task ListOrders_SortIsStable_NewestFirst()
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var first = await CreateOrderForClientAsync(client, "sort-0", seatIndex: 0);
        await ExpireOrderHoldAsync(first);
        var second = await CreateOrderForClientAsync(client, "sort-1", seatIndex: 1);
        await ExpireOrderHoldAsync(second);
        var third = await CreateOrderForClientAsync(client, "sort-2", seatIndex: 2);

        using var response = await client.GetAsync("/api/booking/orders?page=1&pageSize=3");
        var items = (await ReadJsonAsync(response)).RootElement.GetProperty("items");

        Assert.Equal(
            [third, second, first],
            items.EnumerateArray().Select(i => i.GetProperty("orderId").GetGuid()).ToArray());
    }

    [Fact]
    public async Task ListOrders_PageBeyondEnd_ReturnsEmptyWithStableEnvelope()
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        await CreateOrderForClientAsync(client, "page-end");

        using var response = await client.GetAsync("/api/booking/orders?page=99&pageSize=20");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, body.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(1, body.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(99, body.RootElement.GetProperty("page").GetInt32());
    }

    // ==================================================================================
    // GET /api/booking/orders/{id}
    // ==================================================================================

    [Fact]
    public async Task GetOrder_Owner_200()
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var orderId = await CreateOrderForClientAsync(client, "detail-owner");

        using var response = await client.GetAsync($"/api/booking/orders/{orderId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal(orderId, body.RootElement.GetProperty("orderId").GetGuid());
        Assert.Equal("PendingPayment", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("VND", body.RootElement.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task GetOrder_ForeignAndMissing_404_IdenticalBody()
    {
        using var owner = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var orderId = await CreateOrderForClientAsync(owner, "detail-scope");

        using var foreign = fixture.CreateClient(BookingPublicApiFixture.ActorB);
        using var foreignResponse = await foreign.GetAsync($"/api/booking/orders/{orderId}");
        using var missingResponse = await foreign.GetAsync($"/api/booking/orders/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);

        var foreignBody = await ReadJsonAsync(foreignResponse);
        var missingBody = await ReadJsonAsync(missingResponse);
        Assert.Equal(
            missingBody.RootElement.GetProperty("message").GetString(),
            foreignBody.RootElement.GetProperty("message").GetString());
        Assert.Equal(
            missingBody.RootElement.GetProperty("detail").GetString(),
            foreignBody.RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain(orderId.ToString(), await foreignResponse.Content.ReadAsStringAsync());
    }

    // ==================================================================================
    // Helpers
    // ==================================================================================

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static long Single(JsonElement items, string property, long quantity) =>
        items.EnumerateArray()
            .Single(i => i.GetProperty("quantity").GetInt32() == quantity)
            .GetProperty(property)
            .GetInt64();

    private async Task<Guid> CreateHoldAsync(Guid seatId, Guid? bucketId, int gaQuantity)
    {
        using var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        using var response = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = seatId } },
                gaItems = bucketId is null
                    ? Array.Empty<object>()
                    : new[] { new { bucketId = bucketId.Value, quantity = gaQuantity } }
            },
            $"hold-{Guid.NewGuid()}"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).RootElement.GetProperty("holdId").GetGuid();
    }

    /// <summary>Hold + order trên đúng một ghế, bằng client (nên là đúng actor đó).</summary>
    private async Task<Guid> CreateOrderOnSeatAsync(HttpClient client, Guid seatId, string keyHint)
    {
        using var holdResponse = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new { showId = BookingPublicApiFixture.ShowId, seats = new[] { new { inventoryUnitId = seatId } } },
            $"hold-{keyHint}"));
        Assert.Equal(HttpStatusCode.Created, holdResponse.StatusCode);
        var holdId = (await ReadJsonAsync(holdResponse)).RootElement.GetProperty("holdId").GetGuid();

        using var orderResponse = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), $"order-{keyHint}"));
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);
        return (await ReadJsonAsync(orderResponse)).RootElement.GetProperty("orderId").GetGuid();
    }

    /// <summary>
    /// Mỗi order cần một hold riêng (UNIQUE orders.HoldId) và một ghế riêng — ghế đã bị
    /// hold thì tạo hold mới sẽ 409 INVENTORY_UNAVAILABLE.
    /// </summary>
    private async Task<Guid> CreateOrderForClientAsync(HttpClient client, string keyHint, int seatIndex = 0)
    {
        var seats = await fixture.GetFreeSeatIdsAsync(seatIndex + 1);
        using var holdResponse = await client.SendAsync(fixture.Json(
            HttpMethod.Post, "/api/booking/holds",
            new
            {
                showId = BookingPublicApiFixture.ShowId,
                seats = new[] { new { inventoryUnitId = seats[seatIndex] } }
            },
            $"hold-{keyHint}"));
        Assert.Equal(HttpStatusCode.Created, holdResponse.StatusCode);
        var holdId = (await ReadJsonAsync(holdResponse)).RootElement.GetProperty("holdId").GetGuid();

        using var orderResponse = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), $"order-{keyHint}"));
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);
        return (await ReadJsonAsync(orderResponse)).RootElement.GetProperty("orderId").GetGuid();
    }

    private async Task ExpireOrderHoldAsync(Guid orderId)
    {
        Guid holdId;
        await using (var db = fixture.CreateBookingDb())
        {
            holdId = await db.Orders.AsNoTracking()
                .Where(order => order.Id == orderId)
                .Select(order => order.HoldId)
                .SingleAsync();
        }

        await ExpireHoldAsync(holdId, DateTime.UtcNow.AddMinutes(-1));
    }

    private async Task ExpireHoldAsync(Guid holdId, DateTime expiresAt)
    {
        await using var db = fixture.CreateBookingDb();
        var hold = await db.Holds.SingleAsync(h => h.Id == holdId);
        hold.ExpiresAt = expiresAt;
        await db.SaveChangesAsync();
        await db.Orders.Where(o => o.HoldId == holdId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.ExpiresAt, expiresAt));

        await using var inv = fixture.CreateInventoryDb();
        var seatIds = await db.HoldItems.AsNoTracking()
            .Where(i => i.HoldId == holdId && i.InventoryUnitId != null)
            .Select(i => i.InventoryUnitId!.Value)
            .ToListAsync();
        await inv.InventoryUnits
            .Where(u => seatIds.Contains(u.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.HoldExpiresAt, expiresAt));
        await inv.InventoryBucketHolds
            .Where(h => h.HoldId == holdId)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.ExpiresAt, expiresAt));
    }
}
