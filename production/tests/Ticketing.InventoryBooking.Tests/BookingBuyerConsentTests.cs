using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Buyer snapshot + bằng chứng chấp thuận điều khoản khi tạo order.
///
/// Trước task này handler ĐÃ validate buyer/terms rồi BỎ QUA — dữ liệu không được
/// lưu ở đâu cả. Các test dưới đây khóa lại ba điều: ghi đúng, không ghi khi thiếu
/// chấp thuận, và không bao giờ rò ra ngoài.
/// </summary>
[Collection("BookingPublicApi")]
public class BookingBuyerConsentTests(BookingPublicApiFixture fixture) : IAsyncLifetime
{
    public async Task InitializeAsync() => await fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static JsonDocument Json(string body) => JsonDocument.Parse(body);

    /// <summary>Mỗi order cần hold riêng + ghế riêng (UNIQUE orders.HoldId, ghế đã hold thì 409).</summary>
    private async Task<Guid> CreateHoldAsync(HttpClient client, int seatIndex, string keyHint)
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
        return Json(await holdResponse.Content.ReadAsStringAsync())
            .RootElement.GetProperty("holdId").GetGuid();
    }

    // ======================================================================
    // Ghi snapshot
    // ======================================================================

    [Fact]
    public async Task CreateOrder_PersistsBuyerSnapshotAndServerTimestamp()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));
        var before = DateTime.UtcNow;

        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var orderId = Json(await response.Content.ReadAsStringAsync())
            .RootElement.GetProperty("orderId").GetGuid();
        var row = await fixture.ReadBuyerConsentAsync(orderId);

        Assert.Equal("Nguyen Van A", row.FullName);
        Assert.Equal("buyer@example.test", row.Email);
        Assert.Equal("0900123456", row.Phone);
        Assert.True(row.TermsAccepted);
        Assert.Equal("2026-01", row.TermsVersion);

        // Mốc chấp thuận do DB quyết định: UTC, nằm trong cửa sổ quanh lúc gọi.
        Assert.NotNull(row.TermsAcceptedAt);
        Assert.Equal(DateTimeKind.Utc, row.TermsAcceptedAt!.Value.Kind);
        Assert.InRange(row.TermsAcceptedAt.Value, before.AddSeconds(-5), DateTime.UtcNow.AddSeconds(5));
    }

    [Fact]
    public async Task CreateOrder_TermsAcceptedAt_IsUtcAndMatchesCreatedAt()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var orderId = Json(await response.Content.ReadAsStringAsync())
            .RootElement.GetProperty("orderId").GetGuid();

        await using var db = fixture.CreateBookingDb();
        var order = await db.Orders.AsNoTracking().FirstAsync(o => o.Id == orderId);
        Assert.NotNull(order.TermsAcceptedAt);
        // Cùng một nguồn thời gian (dbNow) nên không được lệch nhau.
        Assert.Equal(order.CreatedAt, order.TermsAcceptedAt);
    }

    [Fact]
    public async Task CreateOrder_TrimmedBuyerValues_ArePersisted()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(fixture.RawOrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N"),
            fullName: "  Le Thi B  ", email: " b@example.test ",
            phone: " 0987654321 ", termsVersion: " 2026-02 "));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var orderId = Json(await response.Content.ReadAsStringAsync())
            .RootElement.GetProperty("orderId").GetGuid();
        var row = await fixture.ReadBuyerConsentAsync(orderId);

        Assert.Equal("Le Thi B", row.FullName);
        Assert.Equal("b@example.test", row.Email);
        Assert.Equal("0987654321", row.Phone);
        Assert.Equal("2026-02", row.TermsVersion);
    }

    // ======================================================================
    // Không tạo order khi thiếu/sai consent
    // ======================================================================

    [Theory]
    [InlineData(false, "Nguyen Van A", "buyer@example.test", "0900123456", "2026-01")]
    [InlineData(true, null, "buyer@example.test", "0900123456", "2026-01")]
    [InlineData(true, "Nguyen Van A", "not-an-email", "0900123456", "2026-01")]
    [InlineData(true, "Nguyen Van A", "buyer@example.test", "123", "2026-01")]
    [InlineData(true, "Nguyen Van A", "buyer@example.test", "0900123456", null)]
    [InlineData(true, "Nguyen Van A", "buyer@example.test", "0900123456", "")]
    public async Task CreateOrder_InvalidBuyerOrTerms_PersistsNothing(
        bool termsAccepted, string? fullName, string? email, string? phone, string? termsVersion)
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(fixture.RawOrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N"),
            fullName, email, phone, termsAccepted, termsVersion));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
        Assert.Equal(0, await db.Orders.SelectMany(o => o.Items).CountAsync());
    }

    [Fact]
    public async Task TermsAcceptedFalse_LeavesHoldUsable_NoOrderRow()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var rejected = await client.SendAsync(fixture.RawOrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N"),
            termsAccepted: false));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(0, await db.Orders.CountAsync());
        Assert.Equal(0, await db.Orders.SelectMany(o => o.Items).CountAsync());
    }

    // ======================================================================
    // Idempotent replay không ghi đè snapshot
    // ======================================================================

    [Fact]
    public async Task Replay_SameKey_ReturnsSameOrder_AndKeepsOriginalSnapshot()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));
        var key = Guid.NewGuid().ToString("N");
        var total = fixture.ExpectedTotal(1, 0);

        using var first = await client.SendAsync(fixture.OrderRequest(holdId, total, key));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await first.Content.ReadAsStringAsync();
        var orderId = Json(firstBody).RootElement.GetProperty("orderId").GetGuid();
        var original = await fixture.ReadBuyerConsentAsync(orderId);

        // Retry CÙNG key nhưng buyer/consent KHÁC — fingerprint phải chặn trước khi ghi.
        using var second = await client.SendAsync(fixture.RawOrderRequest(
            holdId, total, key,
            fullName: "Nguoi Lau Qua", email: "khac@example.test",
            phone: "0111222333", termsVersion: "2099-99"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Orders.CountAsync());

        var after = await fixture.ReadBuyerConsentAsync(orderId);
        Assert.Equal(original, after);
    }

    [Fact]
    public async Task Replay_SameKeySameBody_ReturnsSameOrderWithoutOverwriting()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));
        var key = Guid.NewGuid().ToString("N");
        var total = fixture.ExpectedTotal(1, 0);

        using var first = await client.SendAsync(fixture.OrderRequest(holdId, total, key));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var orderId = Json(await first.Content.ReadAsStringAsync())
            .RootElement.GetProperty("orderId").GetGuid();
        var original = await fixture.ReadBuyerConsentAsync(orderId);

        using var second = await client.SendAsync(fixture.OrderRequest(holdId, total, key));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var replayId = Json(await second.Content.ReadAsStringAsync())
            .RootElement.GetProperty("orderId").GetGuid();

        Assert.Equal(orderId, replayId);

        await using var db = fixture.CreateBookingDb();
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(1, await db.Orders.SelectMany(o => o.Items).CountAsync());
        Assert.Equal(original, await fixture.ReadBuyerConsentAsync(orderId));
    }

    // ======================================================================
    // PII không rò ra ngoài
    // ======================================================================

    [Fact]
    public async Task CreateGetList_Responses_ContainNoBuyerOrConsentFields()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var created = await client.SendAsync(
            fixture.OrderRequest(holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N")));
        var createBody = await created.Content.ReadAsStringAsync();
        var orderId = Json(createBody).RootElement.GetProperty("orderId").GetGuid();

        using var detail = await client.GetAsync($"/api/booking/orders/{orderId}");
        var detailBody = await detail.Content.ReadAsStringAsync();

        using var list = await client.GetAsync("/api/booking/orders");
        var listBody = await list.Content.ReadAsStringAsync();

        foreach (var (name, body) in new[] { ("create", createBody), ("get", detailBody), ("list", listBody) })
        {
            AssertNoBuyerPii(name, body);
        }

        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    [Fact]
    public async Task HoldResponses_ContainNoBuyerOrConsentFields()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var get = await client.GetAsync($"/api/booking/holds/{holdId}");
        AssertNoBuyerPii("hold-get", await get.Content.ReadAsStringAsync());

        using var create = await client.SendAsync(fixture.OrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N")));
        AssertNoBuyerPii("order-create", await create.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ValidationError_Detail_DoesNotEchoBuyerValues()
    {
        var client = fixture.CreateClient(BookingPublicApiFixture.ActorA);
        var holdId = await CreateHoldAsync(client, 0, Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(fixture.RawOrderRequest(
            holdId, fixture.ExpectedTotal(1, 0), Guid.NewGuid().ToString("N"),
            fullName: "Khong Hop Le", email: "sai-roi", phone: "0900123456"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        AssertNoBuyerPii("validation-error", body);
        // Giá trị sai không bị chép nguyên si vào thông báo lỗi.
        Assert.DoesNotContain("sai-roi", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Khong Hop Le", body, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertNoBuyerPii(string label, string body)
    {
        foreach (var forbidden in new[]
                 {
                     "Nguyen Van A", "buyer@example.test", "0900123456", "2026-01",
                     "fullName", "buyerFullName", "buyerEmail", "buyerPhone", "email", "phone",
                     "termsAccepted", "termsVersion", "termsAcceptedAt"
                 })
        {
            Assert.False(
                body.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                $"{label}: response chứa '{forbidden}' — PII/consent bị rò ra ngoài. Body: {body}");
        }
    }
}
