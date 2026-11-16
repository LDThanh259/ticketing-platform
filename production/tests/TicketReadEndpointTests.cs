using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ticketing.Api;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Buyer đọc vé đã phát hành: <c>GET /api/v1/me/tickets</c>.
///
/// Chứng minh ở biên HTTP (InMemory): chủ vé thấy vé của mình, KHÔNG thấy vé người
/// khác, không cần truyền <c>actorId</c> (và truyền cũng bị bỏ qua), phải đăng nhập mới
/// đọc được, và cursor phân trang không lặp/mất vé.
///
/// Số vé và ràng buộc DB do <see cref="TicketIssuancePostgresTests"/> lo.
/// </summary>
public sealed class TicketReadEndpointTests : IDisposable
{
    private const string Path = "/api/v1/me/tickets";

    private static readonly Guid BuyerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherBuyerId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly WebApplicationFactory<Program> _factory;
    private readonly Guid _orderId = Guid.NewGuid();
    private readonly Guid _orderItemId = Guid.NewGuid();
    private readonly Guid _showId = Guid.NewGuid();

    public TicketReadEndpointTests()
    {
        var database = $"tickets-read-{Guid.NewGuid():N}";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            builder.ConfigureServices(services =>
            {
                Configure<TicketingDbContext>(services, database);
                Configure<BookingDbContext>(services, database);
            });
        });
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Unauthenticated_Is401_AndNeverReturnsTickets()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var response = await client.GetAsync(Path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Buyer_ReadsOnlyTheirOwnIssuedTickets()
    {
        await SeedAsync();

        var body = await ReadJsonAsync(await GetAsync(BuyerId));

        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        Assert.All(items, i =>
        {
            Assert.Equal(_showId.ToString(), i.GetProperty("showId").GetString());
            Assert.Equal("Issued", i.GetProperty("status").GetString());
            Assert.Equal(_orderId.ToString(), i.GetProperty("orderId").GetString());
            Assert.False(i.TryGetProperty("token", out _));
            Assert.False(i.TryGetProperty("qr", out _));
        });
        Assert.Equal(
            new[] { 1, 2, 3 },
            items.Select(i => i.GetProperty("ordinal").GetInt32()).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task Buyer_IgnoresAnActorIdSuppliedByTheClient()
    {
        await SeedAsync();

        var client = await NewClientAsync(OtherBuyerId);
        var response = await client.GetAsync($"{Path}?actorId={BuyerId}");
        var body = await ReadJsonAsync(response);

        // Owner resolve từ session, không bao giờ từ query string: client tự chỉ định
        // actorId của người khác vẫn chỉ thấy vé của chính mình (rỗng).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task EmptyAccount_ReturnsEmptyPage_NotAnError()
    {
        var body = await ReadJsonAsync(await GetAsync(OtherBuyerId));

        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.False(body.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Cursor_PagesThroughEveryTicketExactlyOnce()
    {
        await SeedAsync();

        var seen = new List<string>();
        string? cursor = null;
        for (var page = 0; page < 5; page++)
        {
            var client = await NewClientAsync(BuyerId);
            var url = $"{Path}?limit=1" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var body = await ReadJsonAsync(await client.GetAsync(url));

            seen.AddRange(body.GetProperty("items").EnumerateArray()
                .Select(i => i.GetProperty("ticketId").GetString()!));

            if (!body.GetProperty("hasMore").GetBoolean())
            {
                cursor = null;
                break;
            }
            cursor = body.GetProperty("nextCursor").GetString();
            Assert.NotNull(cursor);
        }

        Assert.Equal(3, seen.Count);
        Assert.Equal(3, seen.Distinct().Count());
    }

    [Fact]
    public async Task GarbageOrForeignCursor_ReturnsAnEmptyPage_NotAnError()
    {
        await SeedAsync();
        var client = await NewClientAsync(OtherBuyerId);

        foreach (var cursor in new[] { "not-base64!!", "e30=", Convert.ToBase64String("2099-01-01T00:00:00.0000000Z|11111111-1111-1111-1111-111111111111"u8) })
        {
            var response = await client.GetAsync($"{Path}?cursor={Uri.EscapeDataString(cursor)}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await ReadJsonAsync(response);
            Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        }
    }

    // ------------------------------------------------------------------

    private static void Configure<TContext>(IServiceCollection services, string database)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options => options.UseInMemoryDatabase(database));
    }

    private async Task SeedAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = _orderId, HoldId = Guid.NewGuid(), ActorId = BuyerId, Status = OrderStatus.Paid,
            AmountMinor = 12500, Currency = "VND", CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            ExpiresAt = DateTime.UtcNow.AddMinutes(5), PaidAt = DateTime.UtcNow.AddMinutes(-9)
        }));
        booking.OrderItems.Add(new OrderItem
        {
            Id = _orderItemId, OrderId = _orderId, TicketTypeId = Guid.NewGuid(),
            UnitPriceMinor = 12500, Quantity = 3
        });
        await booking.SaveChangesAsync();

        var ticketing = scope.ServiceProvider.GetRequiredService<TicketingDbContext>();
        foreach (var ordinal in new[] { 1, 2, 3 })
        {
            ticketing.Tickets.Add(new Ticket
            {
                Id = TicketIssuer.TicketId(_orderItemId, ordinal), OrderItemId = _orderItemId, Ordinal = ordinal,
                ShowId = _showId, ActorId = BuyerId, Status = TicketStatus.Issued, TokenVersion = 1,
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(ordinal)
            });
        }
        await ticketing.SaveChangesAsync();
    }

    private async Task<HttpResponseMessage> GetAsync(Guid actor) =>
        await (await NewClientAsync(actor)).GetAsync(Path);

    private async Task<HttpClient> NewClientAsync(Guid actor)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateOidcSessionAsync(_factory, actor);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        return client;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
}
