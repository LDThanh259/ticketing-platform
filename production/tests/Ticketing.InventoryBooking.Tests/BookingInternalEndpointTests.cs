using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ticketing.Booking.Api;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

[Collection("BookingConfirmEndpoint")]
public sealed class BookingInternalEndpointTests(BookingInternalEndpointFixture fixture)
{
    [Fact]
    public async Task Confirm_ExpiredHold_ReturnsConflict_AndLeavesHoldUnconverted()
    {
        var holdId = await fixture.SeedHoldAsync(DateTime.UtcNow.AddMinutes(-1));

        using var response = await fixture.Client.PostAsync($"/internal/holds/{holdId}/confirm", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(HoldStatus.Active, await fixture.ReadHoldStatusAsync(holdId));
    }

    [Fact]
    public async Task Confirm_MissingSeatInventory_ReturnsFailure_AndLeavesHoldUnconverted()
    {
        var missingSeatId = Guid.NewGuid();
        var holdId = await fixture.SeedSeatHoldAsync(missingSeatId, DateTime.UtcNow.AddMinutes(10));

        using var response = await fixture.Client.PostAsync($"/internal/holds/{holdId}/confirm", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(HoldStatus.Active, await fixture.ReadHoldStatusAsync(holdId));
    }

    [Fact]
    public async Task Confirm_ConcurrentRequests_OnlyOneConvertsHold()
    {
        var seatId = Guid.NewGuid();
        var holdId = await fixture.SeedHeldSeatHoldAsync(seatId);

        var responses = await Task.WhenAll(
            fixture.Client.PostAsync($"/internal/holds/{holdId}/confirm", null),
            fixture.Client.PostAsync($"/internal/holds/{holdId}/confirm", null));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).OrderBy(status => status).ToArray());
        Assert.Equal(HoldStatus.Converted, await fixture.ReadHoldStatusAsync(holdId));
        foreach (var response in responses)
            response.Dispose();
    }

    [Fact]
    public async Task Confirm_ShowCancelledAfterHold_ReturnsConflict_AndLeavesHoldUnconverted()
    {
        var seatId = Guid.NewGuid();
        var holdId = await fixture.SeedHeldSeatHoldAsync(seatId);
        fixture.ShowAccessibility.ShowIsSubscribable = false;

        try
        {
            using var response = await fixture.Client.PostAsync($"/internal/holds/{holdId}/confirm", null);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(HoldStatus.Active, await fixture.ReadHoldStatusAsync(holdId));
            Assert.Equal(InventoryUnitStatus.Held, await fixture.ReadSeatStatusAsync(seatId));
        }
        finally
        {
            fixture.ShowAccessibility.ShowIsSubscribable = true;
        }
    }
}

[CollectionDefinition("BookingConfirmEndpoint", DisableParallelization = true)]
public sealed class BookingConfirmEndpointCollection : ICollectionFixture<BookingInternalEndpointFixture>;

public sealed class BookingInternalEndpointFixture : IAsyncLifetime{
    private const string DatabaseName = "ticketing_confirm_test";
    private const string ActorId = "00000000-0000-0000-0000-000000000001";

    public string ConnectionString { get; } =
        Environment.GetEnvironmentVariable("TICKETING_CONFIRM_TEST_DB")
        ?? $"Host=127.0.0.1;Port=5433;Database={DatabaseName};Username=postgres;Password=postgres";

    public HttpClient Client { get; private set; } = null!;
    public ToggleShowAccessibilityChecker ShowAccessibility { get; } = new();    private IHost Host { get; set; } = null!;

    public async Task InitializeAsync()
    {
        await EnsureDatabaseExistsAsync();

        var options = new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ConnectionString).Options;
        await using (var inventory = new InventoryDbContext(options))
        {
            await inventory.Database.EnsureDeletedAsync();
            await inventory.Database.MigrateAsync();
        }

        var bookingOptions = new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options;
        await using (var booking = new BookingDbContext(bookingOptions))
            await booking.Database.MigrateAsync();

        Host = await new HostBuilder()
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = ConnectionString
            }))
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, AdminAuthenticationHandler>("Test", _ => { });
                    services.AddAuthorization(options => options.AddPolicy("Admin", policy => policy.RequireRole("admin")));
                    services.AddDbContext<BookingDbContext>(options => options.UseNpgsql(ConnectionString));
                    services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(ConnectionString));
                    services.AddScoped<ICrossModuleUnitOfWork, CrossModuleUnitOfWork>();
                    services.AddScoped<IAvailabilityNotifier, NullAvailabilityNotifier>();
                    services.AddScoped<IInventoryReservationService, InventoryReservationService>();
                    services.AddSingleton<IShowAccessibilityChecker>(ShowAccessibility);
                    services.AddScoped<ICurrentUserContext, TestCurrentUserContext>();
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapBookingInternalEndpoints());
                }))
            .StartAsync();

        Client = Host.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Host.StopAsync();
        Host.Dispose();
    }

    public async Task<Guid> SeedHoldAsync(DateTime expiresAt)
    {
        var holdId = Guid.NewGuid();
        await using var db = CreateBookingDb();
        db.Holds.Add(new Hold
        {
            Id = holdId,
            ShowId = Guid.NewGuid(),
            ActorId = Guid.Parse(ActorId),
            Status = HoldStatus.Active,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return holdId;
    }

    public async Task<Guid> SeedSeatHoldAsync(Guid seatId, DateTime expiresAt)
    {
        var holdId = await SeedHoldAsync(expiresAt);
        await using var db = CreateBookingDb();
        db.HoldItems.Add(new HoldItem { Id = Guid.NewGuid(), HoldId = holdId, InventoryUnitId = seatId, Quantity = 1 });
        await db.SaveChangesAsync();
        return holdId;
    }

    public async Task<Guid> SeedHeldSeatHoldAsync(Guid seatId)
    {
        var holdId = await SeedSeatHoldAsync(seatId, DateTime.UtcNow.AddMinutes(10));
        await using var db = CreateInventoryDb();
        db.InventoryUnits.Add(new InventoryUnit
        {
            Id = seatId,
            ShowId = (await ReadHoldAsync(holdId)).ShowId,
            TicketTypeId = Guid.NewGuid(),
            SeatDefinitionId = Guid.NewGuid(),
            RowLabel = "A",
            SeatNumber = "1",
            Status = InventoryUnitStatus.Held,
            ActiveHoldId = holdId,
            HoldExpiresAt = DateTime.UtcNow.AddMinutes(10),
            Version = 0
        });
        await db.SaveChangesAsync();
        return holdId;
    }

    public async Task<HoldStatus> ReadHoldStatusAsync(Guid holdId) => (await ReadHoldAsync(holdId)).Status;

    public async Task<InventoryUnitStatus> ReadSeatStatusAsync(Guid seatId)
    {
        await using var db = CreateInventoryDb();
        var seat = await db.InventoryUnits.AsNoTracking().SingleAsync(x => x.Id == seatId);
        return seat.Status;
    }

    private async Task<Hold> ReadHoldAsync(Guid holdId)
    {
        await using var db = CreateBookingDb();
        return await db.Holds.SingleAsync(x => x.Id == holdId);
    }

    private BookingDbContext CreateBookingDb() => new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options);
    private InventoryDbContext CreateInventoryDb() => new(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ConnectionString).Options);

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

internal sealed class AdminAuthenticationHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new System.Security.Claims.ClaimsIdentity("Test");
        identity.AddClaim(new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "00000000-0000-0000-0000-000000000001"));
        identity.AddClaim(new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "admin"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(identity), Scheme.Name)));
    }
}

public sealed class ToggleShowAccessibilityChecker : IShowAccessibilityChecker{
    public bool ShowIsSubscribable { get; set; } = true;

    public Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult(ShowIsSubscribable);
}

internal sealed class TestCurrentUserContext : ICurrentUserContext
{
    public Guid? UserId => Guid.Parse("00000000-0000-0000-0000-000000000001");
    public string? UserEmail => "admin@example.test";
    public string? AuthStrength => "test";
    public bool IsAuthenticated => true;
    public IReadOnlyList<string> Roles => ["admin"];
    public IReadOnlyList<string> Permissions => [];
    public bool HasPermission(string permission) => false;
    public bool HasRole(string role) => role == "admin";
}
