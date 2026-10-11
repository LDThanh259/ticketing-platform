using Microsoft.Extensions.Diagnostics.HealthChecks;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Infrastructure.Health;

public sealed class OutboxReadinessCheck(
    IConfiguration configuration,
    IOutboxRepository outbox) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue("Outbox:Enabled", false))
            return HealthCheckResult.Unhealthy("The outbox worker is disabled.");

        var quarantined = await outbox.GetQuarantinedCountAsync(cancellationToken);
        if (quarantined > 0)
            return HealthCheckResult.Unhealthy($"There are {quarantined} unpublished outbox message(s) in quarantine.");

        var age = await outbox.GetOldestPendingAgeSecondsAsync(cancellationToken);
        var limit = Math.Max(configuration.GetValue("Outbox:MaxPendingAgeSeconds", 600), 1);
        return age > limit
            ? HealthCheckResult.Unhealthy($"Oldest pending outbox message is {age:F0}s old (limit {limit}s).")
            : HealthCheckResult.Healthy();
    }
}
