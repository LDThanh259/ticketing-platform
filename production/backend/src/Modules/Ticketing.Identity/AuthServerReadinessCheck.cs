using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Ticketing.Identity;

public sealed class AuthServerReadinessCheck(
    AuthServerOptions options,
    IHostEnvironment environment) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(options.Issuer, UriKind.Absolute, out var issuer))
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("AuthServer issuer is not an absolute URI."));
        }

        if (!environment.IsDevelopment() && issuer.Scheme != Uri.UriSchemeHttps)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("AuthServer issuer must use HTTPS outside Development."));
        }

        if (!environment.IsDevelopment() && string.IsNullOrWhiteSpace(options.SigningCertificatePath))
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("AuthServer signing certificate is not configured."));
        }

        if (!environment.IsDevelopment() && string.IsNullOrWhiteSpace(options.DataProtectionKeyPath))
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("AuthServer Data Protection key path is not configured."));
        }

        return Task.FromResult(HealthCheckResult.Healthy());
    }
}
