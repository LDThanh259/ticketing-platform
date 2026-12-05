using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Metrics;
using Ticketing.Booking;
using Ticketing.Infrastructure;
using Ticketing.Infrastructure.Health;
using Ticketing.Ticketing;
using Ticketing.Ticketing.Workers;

var builder = WebApplication.CreateBuilder(args);
builder.Host.ConfigureHostOptions(options => options.ShutdownTimeout = TimeSpan.FromSeconds(75));

if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Postgres")))
    throw new InvalidOperationException("ConnectionStrings:Postgres is required.");
if (!builder.Configuration.GetValue<bool>("RabbitMq:Enabled"))
    throw new InvalidOperationException("RabbitMq:Enabled must be true for the ticket issuance worker.");

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddTicketIssuanceReaders(builder.Configuration);
builder.Services.AddTicketIssuanceCore(builder.Configuration);
// Module extensions register their regular hosted workers. This process only runs the
// ticket issuance consumer; the API keeps the Outbox and reconciliation workers.
builder.Services.RemoveAll<IHostedService>();
var workerStatus = new TicketIssuanceWorkerStatus();
builder.Services.AddSingleton(workerStatus);
builder.Services.AddHostedService<PaymentConfirmedRabbitMqWorker>();
builder.Services.AddHealthChecks()
    .AddCheck<PostgresReadinessCheck>("worker-postgres", tags: ["worker-readiness"])
    .AddCheck("ticket-issuance-consumer", workerStatus, tags: ["worker-readiness"]);
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics =>
    {
        metrics.AddMeter("Ticketing.Ticketing.Issuance");
        if (builder.Configuration.GetValue("Observability:Otlp:Enabled", true))
            metrics.AddOtlpExporter();
    });

var app = builder.Build();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("worker-readiness")
});
await app.RunAsync();
