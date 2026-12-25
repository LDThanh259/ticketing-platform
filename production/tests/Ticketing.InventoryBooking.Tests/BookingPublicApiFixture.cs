using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Booking;
using Ticketing.Booking.Api;
using Ticketing.Booking.Application;
using Ticketing.Booking.Application.Commands;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Host thật cho public Booking API: TestServer + PostgreSQL thật + đúng DI production
/// (BookingIdempotencyStore, CreateHoldHandler, CancelHoldHandler, CreateOrderHandler,
/// BookingQueries, CrossModuleUnitOfWork). Không mock handler — mọi invariant
/// transaction/idempotency/owner-scope đều cần DB thật mới kiểm chứng được.
///
/// Actor lấy từ header <c>X-Test-Actor</c> để test được "owner" và "foreign actor"
/// trên cùng một server. Header chỉ tồn tại trong test host này.
/// </summary>
public sealed class BookingPublicApiFixture : IAsyncLifetime
{
    private const string DatabaseName = "ticketing_booking_api_test";

    public const string ShowId = "5f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a30";
    public const string TtSeatId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a21";
    public const string TtGaId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a22";

    /// <summary>Section của hạng vé reserved trong Catalog giả (D10a chụp vào allocation).</summary>
    public const string SeatSectionId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a41";

    /// <summary>Map version của show trong Catalog giả — giá trị mà order phải chụp lại.</summary>
    public const string ShowMapVersionId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a42";

    /// <summary>Giá ghế trong Catalog giả (VND, đồng).</summary>
    public const long SeatPrice = 500_000;

    /// <summary>Giá vé GA trong Catalog giả (VND, đồng).</summary>
    public const long GaPrice = 200_000;

    public string ConnectionString { get; } = new NpgsqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("TICKETING_BOOKING_API_TEST_DB")
        ?? $"Host=127.0.0.1;Port=5433;Database={DatabaseName};Username=postgres;Password=postgres")
    {
        MaxPoolSize = 20,
        ConnectionIdleLifetime = 60
    }.ConnectionString;

    public HttpClient Client { get; private set; } = null!;

    /// <summary>Đổi giá Catalog để test PRICE_CHANGED mà không cần sửa DB thật.</summary>
    public decimal? SeatPriceOverride { get; set; }

    public bool ShowIsSubscribable { get; set; } = true;

    /// <summary>
    /// Map version mà Catalog giả trả về. Đặt null để mô phỏng show không còn map: Booking phải
    /// DỪNG tạo order thay vì phát vé thiếu snapshot (D10a).
    /// </summary>
    public bool HasShowMap { get; set; } = true;
    public Ticketing.Core.Contracts.MapDefinition.VenueMapDto? ShowMapSnapshot { get; private set; }

    /// <summary>Section mà Catalog giả trả về cho hạng vé ghế. Null = ghế reserved không có section.</summary>
    public Guid? SeatSectionIdOverride { get; set; } = Guid.Parse(SeatSectionId);

    /// <summary>Tắt ticket type để mô phỏng "trạng thái bán đổi giữa attempt đầu và retry".</summary>
    public bool SeatIsActive { get; set; } = true;

    /// <summary>
    /// Currency mà hạng vé giả trả về. Test đổi sang USD/EUR để chứng minh order chụp
    /// đúng currency của Catalog và quy đổi minor unit theo số chữ số thập phân.
    /// </summary>
    public string Currency { get; set; } = CurrencyCatalog.DefaultCode;
    public const int TestFeePolicyVersion = 1;

    private IHost Host { get; set; } = null!;
    private bool _schemaInitialized;

    public async Task InitializeAsync() => await StartAsync();

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (Host is not null)
        {
            await Host.StopAsync();
            Host.Dispose();
        }
    }

    // ------------------------------------------------------------------
    // Test helpers
    // ------------------------------------------------------------------

    public static Guid ActorA => Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    public static Guid ActorB => Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    /// <summary>HttpClient mới với actor cụ thể — mỗi test dùng client riêng nên header không rò.</summary>
    public HttpClient CreateClient(Guid actor)
    {
        var client = Host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-Actor", actor.ToString());
        return client;
    }

    public HttpRequestMessage Json(HttpMethod method, string path, object? body, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(
                JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
        }

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return request;
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options);

    public InventoryDbContext CreateInventoryDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task ReplaceActiveTestFeePolicyAsync(int version, long fixedFeeMinor)
    {
        await using var db = CreateBookingDb();
        var now = DateTime.UtcNow;
        var active = await db.FeePolicies.SingleAsync(policy => policy.Status == FeePolicyStatus.Active);
        active.Status = FeePolicyStatus.Retired;
        active.EffectiveTo = now;
        db.FeePolicies.Add(new FeePolicy
        {
            Id = Guid.NewGuid(),
            Version = version,
            Status = FeePolicyStatus.Active,
            EffectiveFrom = now,
            FeeType = PlatformFeeType.FixedPerOrder,
            FixedPerOrderMinor = fixedFeeMinor,
            VatEnabled = false,
            RoundingMode = FeeRoundingMode.HalfUp,
            CurrencyCodesJson = active.CurrencyCodesJson,
            FeeBearer = FeeBearer.Organizer,
            RefundFeeRulesJson = active.RefundFeeRulesJson,
            CreatedAt = now
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Reset schema + seed tồn kho cho show/ticket type cố định của fixture.</summary>
    public async Task ResetAsync()
    {
        var ddl = ConnectionString + ";Pooling=false";
        var invOptions = new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ddl).Options;
        var bkOptions = new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ddl).Options;

        if (!_schemaInitialized)
        {
            await EnsureDatabaseExistsAsync();
            await using (var inv = new InventoryDbContext(invOptions))
            {
                await inv.Database.EnsureDeletedAsync();
            }

            await using (var inv = new InventoryDbContext(invOptions))
            {
                await inv.Database.MigrateAsync();
            }

            await using (var bk = new BookingDbContext(bkOptions))
            {
                await bk.Database.MigrateAsync();
            }

            _schemaInitialized = true;
        }
        else
        {
            await using (var inv = new InventoryDbContext(invOptions))
            {
                await PostgresTestDatabase.TruncateAsync(inv);
            }

            await using (var bk = new BookingDbContext(bkOptions))
            {
                await PostgresTestDatabase.TruncateAsync(bk);
            }

            // This table is owned by PostgresBookingRateLimitStore, outside BookingDbContext.
            // Clear it with the rest of the fixture data so earlier API tests do not exhaust
            // the fixed ActorA/ActorB budgets for later tests.
            await using var rateLimitConnection = new NpgsqlConnection(ddl);
            await rateLimitConnection.OpenAsync();
            await using var clearRateLimits = new NpgsqlCommand(
                "TRUNCATE TABLE \"booking_rate_limit_counters\"", rateLimitConnection);
            await clearRateLimits.ExecuteNonQueryAsync();
        }

        SeatPriceOverride = null;
        ShowIsSubscribable = true;
        SeatIsActive = true;
        // The fixture prices below are VND major-unit values (500,000 / 200,000).
        // Keep this synthetic Catalog on VND; currency-specific tests override it explicitly.
        Currency = "VND";
        HasShowMap = true;
        SeatSectionIdOverride = Guid.Parse(SeatSectionId);

        await using (var booking = new BookingDbContext(bkOptions))
        {
            booking.FeePolicies.Add(new FeePolicy
            {
                Id = Guid.NewGuid(),
                Version = TestFeePolicyVersion,
                Status = FeePolicyStatus.Active,
                EffectiveFrom = DateTime.UtcNow.AddHours(-1),
                FeeType = PlatformFeeType.FixedPerOrder,
                FixedPerOrderMinor = 0,
                VatEnabled = false,
                RoundingMode = FeeRoundingMode.HalfUp,
                CurrencyCodesJson = JsonSerializer.Serialize(CurrencyCatalog.Supported.Select(currency => currency.Code)),
                FeeBearer = FeeBearer.Organizer,
                RefundFeeRulesJson = JsonSerializer.Serialize(Enum.GetValues<RefundReason>()
                    .ToDictionary(reason => reason.ToString(), _ => false)),
                CreatedAt = DateTime.UtcNow
            });
            await booking.SaveChangesAsync();
        }

        var showId = Guid.Parse(ShowId);
        await using var seed = new InventoryDbContext(invOptions);
        seed.InventoryUnits.AddRange(Enumerable.Range(1, 10).Select(i => new InventoryUnit
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            TicketTypeId = Guid.Parse(TtSeatId),
            SeatDefinitionId = Guid.NewGuid(),
            RowLabel = "B",
            SeatNumber = i.ToString(),
            Status = InventoryUnitStatus.Available,
            Version = 0
        }));
        seed.InventoryBuckets.Add(new InventoryBucket
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            TicketTypeId = Guid.Parse(TtGaId),
            SellableCapacity = 100,
            SoldQuantity = 0,
            HeldQuantity = 0
        });
        await seed.SaveChangesAsync();
        var copiedSeats = await seed.InventoryUnits.AsNoTracking().Where(u => u.ShowId == showId).ToListAsync();
        var copiedRows = copiedSeats.GroupBy(u => u.RowLabel).Select((row, i) => new Ticketing.Core.Contracts.MapDefinition.MapRowDto(
            Guid.NewGuid(), row.Key, i, row.Count(), row.Select(u => new Ticketing.Core.Contracts.MapDefinition.MapSeatDto(
                u.SeatDefinitionId, u.SeatNumber, null, null, true)).ToArray())).ToArray();
        ShowMapSnapshot = new Ticketing.Core.Contracts.MapDefinition.VenueMapDto(showId, null, 0, null, 1,
            [new Ticketing.Core.Contracts.MapDefinition.MapSectionDto(Guid.Parse(SeatSectionId), "Section", 1, null, null, null, copiedSeats.Count, copiedRows)]);
    }

    public async Task<(Guid unitId1, Guid unitId2, Guid bucketId)> GetSeedIdsAsync()
    {
        await using var inv = CreateInventoryDb();
        var units = await inv.InventoryUnits
            .Where(u => u.ShowId == Guid.Parse(ShowId))
            .OrderBy(u => u.SeatNumber)
            .Select(u => u.Id)
            .Take(2)
            .ToListAsync();
        var bucketId = await inv.InventoryBuckets
            .Where(b => b.ShowId == Guid.Parse(ShowId))
            .Select(b => b.Id)
            .FirstAsync();
        return (units[0], units[1], bucketId);
    }

    public async Task<List<Guid>> GetFreeSeatIdsAsync(int take)
    {
        await using var inv = CreateInventoryDb();
        return await inv.InventoryUnits
            .AsNoTracking()
            .Where(u => u.ShowId == Guid.Parse(ShowId))
            .OrderBy(u => u.SeatNumber)
            .Select(u => u.Id)
            .Take(take)
            .ToListAsync();
    }

    public async Task<InventoryUnitStatus> ReadSeatStatusAsync(Guid seatId)
    {
        await using var db = CreateInventoryDb();
        return await db.InventoryUnits.AsNoTracking().Where(u => u.Id == seatId).Select(u => u.Status).FirstAsync();
    }

    public async Task<int> ReadBucketHeldAsync(Guid bucketId)
    {
        await using var db = CreateInventoryDb();
        return await db.InventoryBuckets.AsNoTracking().Where(b => b.Id == bucketId).Select(b => b.HeldQuantity).FirstAsync();
    }

    public async Task<int> CountReleasedGaHoldsAsync(Guid holdId)
    {
        await using var db = CreateInventoryDb();
        return await db.InventoryBucketHolds.AsNoTracking().CountAsync(h => h.HoldId == holdId && h.Released);
    }

    /// <summary>Đẩy bản ghi idempotency về quá khứ để giả lập hết retention (24h).</summary>
    public async Task AgeIdempotencyRecordAsync(string scope, DateTime expiresAt)
    {
        await using var db = CreateBookingDb();
        await db.IdempotencyRecords
            .Where(r => r.Scope == scope)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, expiresAt));
    }

    public async Task<int> CountIdempotencyRecordsAsync(string scope)
    {
        await using var db = CreateBookingDb();
        return await db.IdempotencyRecords.AsNoTracking().CountAsync(r => r.Scope == scope);
    }

    public async Task<Ticketing.Booking.Domain.HoldStatus> ReadHoldStatusAsync(Guid holdId)
    {
        await using var db = CreateBookingDb();
        return await db.Holds.AsNoTracking().Where(h => h.Id == holdId).Select(h => h.Status).FirstAsync();
    }

    /// <summary>Đọc snapshot buyer/consent đã ghi xuống DB cho một order.</summary>
    public async Task<BuyerConsentRow> ReadBuyerConsentAsync(Guid orderId)
    {
        await using var db = CreateBookingDb();
        return await db.Orders.AsNoTracking().Where(o => o.Id == orderId)
            .Select(o => new BuyerConsentRow(
                o.BuyerFullName, o.BuyerEmail, o.BuyerPhone,
                o.TermsAccepted, o.TermsVersion, o.TermsAcceptedAt))
            .FirstAsync();
    }

    /// <summary>Thân checkout hợp lệ — buyer/terms mặc định hợp lệ cho mọi happy path.</summary>
    public HttpRequestMessage OrderRequest(Guid holdId, long acceptedTotal, string idempotencyKey) =>
        Json(
            HttpMethod.Post, "/api/booking/orders",
            new
            {
                holdId,
                buyer = new
                {
                    fullName = "Nguyen Van A",
                    email = "buyer@example.test",
                    phone = "0900123456"
                },
                termsAccepted = true,
                termsVersion = "2026-01",
                acceptedTotal,
                acceptedFeePolicyVersion = TestFeePolicyVersion
            },
            idempotencyKey);

    /// <summary>
    /// Thân checkout có kèm <c>acceptedCurrency</c> để test đường so khớp currency.
    /// Cả hai trường chỉ để SO SÁNH — server luôn lấy tiền và currency từ Catalog.
    /// </summary>
    public HttpRequestMessage OrderRequest(
        Guid holdId, long acceptedTotal, string idempotencyKey, string? acceptedCurrency) =>
        Json(
            HttpMethod.Post, "/api/booking/orders",
            new
            {
                holdId,
                buyer = new
                {
                    fullName = "Nguyen Van A",
                    email = "buyer@example.test",
                    phone = "0900123456"
                },
                termsAccepted = true,
                termsVersion = "2026-01",
                acceptedTotal,
                acceptedCurrency,
                acceptedFeePolicyVersion = TestFeePolicyVersion
            },
            idempotencyKey);

    /// <summary>
    /// Thân checkout với buyer/terms điền thẳng từ tham số (kể cả null/rỗng) để test
    /// đường validation — không có giá trị thay thế nào bị chèn âm thầm.
    /// </summary>
    public HttpRequestMessage RawOrderRequest(
        Guid holdId, long acceptedTotal, string idempotencyKey,
        string? fullName = null, string? email = null, string? phone = null,
        bool termsAccepted = true, string? termsVersion = "2026-01") =>
        Json(
            HttpMethod.Post, "/api/booking/orders",
            new
            {
                holdId,
                buyer = new { fullName, email, phone },
                termsAccepted,
                termsVersion,
                acceptedTotal,
                acceptedFeePolicyVersion = TestFeePolicyVersion
            },
            idempotencyKey);

    /// <summary>Tổng tiền server tính cho 1 ghế + 2 vé GA (dùng để đối chiếu acceptedTotal).</summary>
    public long ExpectedTotal(int seats, int ga) => seats * SeatPrice + ga * GaPrice;

    /// <summary>
    /// Tổng tiền (minor unit) mà server PHẢI tính cho lựa chọn hiện tại, theo currency
    /// đang được fixture phục vụ. Không hardcode VND để test USD/EUR không vô tình
    /// dùng lại con số của VND.
    /// </summary>
    public long ExpectedTotal(int seats, int ga, string? currency = null) =>
        seats * CurrencyCatalog.ToMinor(SeatPriceOverride ?? SeatPrice, currency ?? Currency)
        + ga * CurrencyCatalog.ToMinor(GaPrice, currency ?? Currency);

    // Scope idempotency phải khớp hệt với BookingIdempotencyStore.
    public const string CreateHoldScope = "holds:create";
    public const string CreateOrderScope = "orders:create";

    // ------------------------------------------------------------------
    // Host
    // ------------------------------------------------------------------

    private async Task StartAsync()
    {
        await EnsureDatabaseExistsAsync();

        var catalog = new MutableCatalogTicketTypeReader(this);

        Host = await new HostBuilder()
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = ConnectionString
            }))
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    // Chính fixture là nguồn cấu hình cho các fake cần toggle runtime.
                    services.AddSingleton(this);
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddAuthentication("Test")
                        .AddScheme<AuthenticationSchemeOptions, HeaderActorAuthenticationHandler>("Test", _ => { });
                    services.AddAuthorization();
                    services.AddDbContext<BookingDbContext>(o => o.UseNpgsql(ConnectionString));
                    services.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(ConnectionString));
                    services.AddScoped<ICrossModuleUnitOfWork, CrossModuleUnitOfWork>();
                    services.AddScoped<IAvailabilityNotifier, NullAvailabilityNotifier>();
                    services.AddScoped<IInventoryReservationService, InventoryReservationService>();
                    services.AddScoped<ICatalogTicketTypeReader>(_ => catalog);
                    services.AddScoped<ICatalogShowMapReader, FixtureCatalogShowMapReader>();
                    services.AddScoped<IInventoryItemMetadataReader, InventoryItemMetadataReader>();
                    services.AddScoped<IShowAccessibilityChecker, FixtureShowAccessibilityChecker>();
                    services.AddScoped<ICurrentUserContext, HttpCurrentUserContext>();

                    // Đúng graph DI của AddBookingModule (module không tự đăng ký DbContext
                    // ở đây vì host test đã cấu hình Postgres thật).
                    services.AddScoped<BookingIdempotencyStore>();
                    services.AddScoped<CreateHoldHandler>();
                    services.AddScoped<CancelHoldHandler>();
                    services.AddScoped<CreateOrderHandler>();
                    services.AddScoped<FeePolicyService>();
                    services.AddScoped<BookingQueries>();
                    services.AddScoped<PendingCheckoutQueries>();
                    services.AddScoped<ICatalogEventPayeeReader, NoPayeeReader>();
                    services.AddScoped<OrderTransferInstructionsQuery>();
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapBookingPublicEndpoints());
                }))
            .StartAsync();

        Client = Host.GetTestClient();
        await ResetAsync();
    }

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        check.Parameters.AddWithValue("name", DatabaseName);
        if (await check.ExecuteScalarAsync() is null)
        {
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{DatabaseName}\"", connection);
            await create.ExecuteNonQueryAsync();
        }
    }
}

/// <summary>Actor lấy từ header test; thiếu header thì request 401 như thật.</summary>
internal sealed class HeaderActorAuthenticationHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string ActorHeader = "X-Test-Actor";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ActorHeader, out var raw)
            || !Guid.TryParse(raw.ToString(), out var actor))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity("Test", ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim("sub", actor.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, actor.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, "customer"));
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

internal sealed class FixtureShowAccessibilityChecker(BookingPublicApiFixture fixture) : IShowAccessibilityChecker
{
    public Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult(fixture.ShowIsSubscribable);
}

/// <summary>Catalog giả cho phép test đổi giá để chứng minh giá do server quyết định.</summary>
internal sealed class MutableCatalogTicketTypeReader(BookingPublicApiFixture fixture) : ICatalogTicketTypeReader
{
    private Dictionary<Guid, TicketTypeValidationDto> Build() => new()
    {
        [Guid.Parse(BookingPublicApiFixture.TtSeatId)] = new(
            Guid.Parse(BookingPublicApiFixture.TtSeatId),
            Guid.Parse(BookingPublicApiFixture.ShowId),
            "VIP Seat",
            (decimal)(fixture.SeatPriceOverride ?? BookingPublicApiFixture.SeatPrice),
            fixture.Currency,
            1, 10, fixture.SeatIsActive,
            DateTime.UtcNow.AddDays(-1),
            DateTime.UtcNow.AddDays(30),
            fixture.SeatSectionIdOverride,
            fixture.SeatIsActive,
            EventId: Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444"),
            ShowEndAt: new DateTime(2027, 5, 1, 21, 30, 0, DateTimeKind.Utc),
            EventName: "Snapshot Event",
            ShowStartAt: new DateTime(2027, 5, 1, 18, 30, 0, DateTimeKind.Utc),
            VenueName: "Snapshot Venue",
            VenueProvince: "Hà Nội",
            VenueAddressDetail: "1 Test Street"),   // D10a: hạng ghế có section; null thì dừng tạo order
        [Guid.Parse(BookingPublicApiFixture.TtGaId)] = new(
            Guid.Parse(BookingPublicApiFixture.TtGaId),
            Guid.Parse(BookingPublicApiFixture.ShowId),
            "GA",
            BookingPublicApiFixture.GaPrice,
            fixture.Currency,
            1, 10, true,
            DateTime.UtcNow.AddDays(-1),
            DateTime.UtcNow.AddDays(30),
            IsOnSale: true,
            EventId: Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444"),
            ShowEndAt: new DateTime(2027, 5, 1, 21, 30, 0, DateTimeKind.Utc),
            EventName: "Snapshot Event",
            ShowStartAt: new DateTime(2027, 5, 1, 18, 30, 0, DateTimeKind.Utc),
            VenueName: "Snapshot Venue",
            VenueProvince: "Hà Nội",
            VenueAddressDetail: "1 Test Street")
    };

    public Task<TicketTypeValidationDto?> GetByIdAsync(Guid ticketTypeId, CancellationToken cancellationToken = default)
        => Task.FromResult(Build().GetValueOrDefault(ticketTypeId));

    public Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
        IReadOnlyCollection<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
    {
        var all = Build();
        IReadOnlyDictionary<Guid, TicketTypeValidationDto> result = all
            .Where(kv => ticketTypeIds.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(
        Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TicketTypeValidationDto>>(Build().Values.ToList());
}

/// <summary>Catalog giả cho <see cref="ICatalogShowMapReader"/> — giá trị đổi được lúc test chạy.</summary>
internal sealed class FixtureCatalogShowMapReader(BookingPublicApiFixture fixture) : ICatalogShowMapReader
{
    public Task<Ticketing.Core.Contracts.MapDefinition.VenueMapDto?> GetShowMapAsync(
        Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult(fixture.HasShowMap && showId == Guid.Parse(BookingPublicApiFixture.ShowId)
            ? fixture.ShowMapSnapshot : null);
}
/// <summary>Ảnh chụp buyer/consent đọc thẳng từ bảng orders (không qua response).</summary>
public sealed record BuyerConsentRow(
    string? FullName, string? Email, string? Phone,
    bool? TermsAccepted, string? TermsVersion, DateTime? TermsAcceptedAt);

/// <summary>Fixture không có tài khoản nhận tiền: đủ để route transfer-instructions khởi tạo được.</summary>
internal sealed class NoPayeeReader : ICatalogEventPayeeReader
{
    public Task<CatalogEventPayeeDto?> GetPayeeAsync(Guid eventId, CancellationToken ct = default) =>
        Task.FromResult<CatalogEventPayeeDto?>(null);
}
