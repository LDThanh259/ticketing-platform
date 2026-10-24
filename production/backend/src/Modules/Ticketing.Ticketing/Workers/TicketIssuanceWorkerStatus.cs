using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Ticketing.Ticketing.Workers;

public sealed class TicketIssuanceWorkerStatus : IHealthCheck
{
    private int _ready;

    public void SetReady(bool ready) => Volatile.Write(ref _ready, ready ? 1 : 0);

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(Volatile.Read(ref _ready) == 1
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Ticket issuance consumer is not connected."));
}
