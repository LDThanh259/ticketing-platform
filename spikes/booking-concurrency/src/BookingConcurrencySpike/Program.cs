using BookingConcurrencySpike.Data;
using BookingConcurrencySpike.Domain;
using BookingConcurrencySpike.Models;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// ---- Configuration ----
var connString = builder.Configuration.GetConnectionString("SpikeDb")
    ?? "Host=localhost;Port=5433;Database=ticketing_spike;Username=spike_user;Password=spike_password_dev_only";

// ---- Services ----
builder.Services.AddSingleton(new NpgsqlDataSourceBuilder(connString).Build());
builder.Services.AddSingleton<SpikeDb>();
builder.Services.AddScoped<HoldService>();
builder.Services.AddScoped<PaymentRaceService>();
builder.Services.AddHostedService<HoldExpiryWorker>();

builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Logging.AddSimpleConsole(o => o.TimestampFormat = "HH:mm:ss.fff ");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// ---- Health ----
app.MapHealthChecks("/health");

// ---- Hold endpoints ----
app.MapPost("/api/holds/reserved", async (
    CreateReservedHoldRequest req,
    HoldService holdSvc,
    CancellationToken ct) =>
{
    var result = await holdSvc.CreateReservedHoldAsync(req, ct);
    return result.Status switch
    {
        HoldResultStatus.Created => Results.Created($"/api/holds/{result.HoldId}", result),
        HoldResultStatus.IdempotentReplay => Results.Ok(result),
        HoldResultStatus.InventoryUnavailable => Results.Conflict(new { code = "INVENTORY_UNAVAILABLE", result.ErrorMessage }),
        HoldResultStatus.IdempotencyConflict => Results.Conflict(new { code = "IDEMPOTENCY_KEY_REUSED", result.ErrorMessage }),
        HoldResultStatus.Deadlock => Results.StatusCode(503),
        _ => Results.Problem(result.ErrorMessage)
    };
})
.WithName("CreateReservedHold");

app.MapPost("/api/holds/ga", async (
    CreateGaHoldRequest req,
    HoldService holdSvc,
    CancellationToken ct) =>
{
    var result = await holdSvc.CreateGaHoldAsync(req, ct);
    return result.Status switch
    {
        HoldResultStatus.Created => Results.Created($"/api/holds/{result.HoldId}", result),
        HoldResultStatus.IdempotentReplay => Results.Ok(result),
        HoldResultStatus.InventoryUnavailable => Results.Conflict(new { code = "INVENTORY_UNAVAILABLE", result.ErrorMessage }),
        HoldResultStatus.IdempotencyConflict => Results.Conflict(new { code = "IDEMPOTENCY_KEY_REUSED", result.ErrorMessage }),
        HoldResultStatus.Deadlock => Results.StatusCode(503),
        _ => Results.Problem(result.ErrorMessage)
    };
})
.WithName("CreateGaHold");

app.Run();

// Make Program accessible for integration tests
public partial class Program { }
