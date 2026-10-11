using System.Diagnostics.Metrics;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Metrics chuẩn System.Diagnostics.Metrics (.NET Meter) cho Identity module
/// (IDENTITY-MIG-013). Không có Prometheus server trong repo — counters sẵn sàng
/// cho OpenTelemetry exporter; ngoài ra worker/controller vẫn log có cấu trúc để
/// ops alert theo log. Chỉ đo count/trạng thái — KHÔNG bao giờ đưa secret/PII.
/// </summary>
public static class IdentityMetrics
{
    private static readonly Meter Meter = new("ticketing.identity", "1.0.0");

    public static readonly Counter<long> LoginFailures = Meter.CreateCounter<long>(
        "identity.login.failures", "count", "Failed password/MFA login attempts (anti-enumeration safe).");

    public static readonly Counter<long> TokenCleanupPruned = Meter.CreateCounter<long>(
        "identity.token_cleanup.pruned", "count", "OpenIddict tokens/authorizations deleted as expired.");

    public static readonly Counter<long> TokenCleanupErrors = Meter.CreateCounter<long>(
        "identity.token_cleanup.errors", "count", "Token cleanup worker errors.");

    private static long _cleanupBacklog;

    private static readonly ObservableGauge<long> CleanupBacklog = Meter.CreateObservableGauge<long>(
        "identity.token_cleanup.backlog",
        () => new Measurement<long>(Interlocked.Read(ref _cleanupBacklog)),
        description: "Number of expired OpenIddict tokens/authorizations still present (last run).");

    public static void ReportCleanupBacklog(long backlog) => Interlocked.Exchange(ref _cleanupBacklog, backlog);
}
