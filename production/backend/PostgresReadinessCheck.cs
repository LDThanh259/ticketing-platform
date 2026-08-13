using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Ticketing.Api;

public sealed class PostgresReadinessCheck(IConfiguration configuration) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("ConnectionStrings:Postgres is not configured."));
        }

        return Task.FromResult(HealthCheckResult.Healthy("PostgreSQL connection string is configured."));
    }
}
