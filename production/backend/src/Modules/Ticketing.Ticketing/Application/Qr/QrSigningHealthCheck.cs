using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Ticketing.Ticketing.Application.Qr;

/// <summary>
/// Health check cho key ký token vé (TICKETING-002).
///
/// <para>Thiếu key không làm API chết — những endpoint khác vẫn phục vụ — nhưng phải BẬT
/// cảnh báo trước khi mở bán, vì không có key thì không cấp được vé QR. Vì vậy check báo
/// <c>Unhealthy</c> khi key ring không dựng được, kèm lý do (KHÔNG kèm PEM).</para>
/// </summary>
public sealed class QrSigningHealthCheck(QrKeyRing keyRing) : IHealthCheck
{
    public const string Name = "ticketing:qr-signing";

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var error = keyRing.ConfigurationError;
        return Task.FromResult(error is null
            ? HealthCheckResult.Healthy("QR signing key configured.")
            : HealthCheckResult.Unhealthy($"QR signing is not configured: {error}"));
    }
}