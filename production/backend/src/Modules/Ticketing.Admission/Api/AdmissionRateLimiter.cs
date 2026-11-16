using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Admission.Api;

/// <summary>Ngưỡng Admission đọc từ cấu hình.</summary>
public sealed class AdmissionRateLimitOptions
{
    public const string SectionName = "Admission:RateLimit";

    /// <summary>Số lần quét tối đa mỗi phút cho một staff.</summary>
    public int CheckInPerStaff { get; set; } = 30;

    /// <summary>Số request đồng bộ offline tối đa mỗi phút cho một staff.</summary>
    public int OfflineSyncPerStaff { get; set; } = 30;

    /// <summary>Số request tra trạng thái scan offline tối đa mỗi phút cho một staff.</summary>
    public int OfflineStatusPerStaff { get; set; } = 30;

    /// <summary>Trần theo IP chỉ cho request chưa xác thực.</summary>
    public int CheckInPerIp { get; set; } = 600;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Tên policy được endpoint Admission tham chiếu.</summary>
public static class AdmissionRateLimitPolicies
{
    public const string CheckIn = "admission-checkin";
    public const string OfflineSync = "admission-offline-sync";
    public const string OfflineStatus = "admission-offline-status";
}

public static class AdmissionRateLimitSetup
{
    public static void AddAdmissionRateLimitPolicies(
        this RateLimiterOptions options, IConfiguration configuration)
    {
        var cfg = configuration.GetSection(AdmissionRateLimitOptions.SectionName)
                       .Get<AdmissionRateLimitOptions>() ?? new AdmissionRateLimitOptions();
        var window = cfg.Window > TimeSpan.Zero ? cfg.Window : TimeSpan.FromMinutes(1);
        var perIp = cfg.CheckInPerIp > 0 ? cfg.CheckInPerIp : 600;
        var sharedStoreEnabled = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("Postgres"));

        Add(options, AdmissionRateLimitPolicies.CheckIn,
            cfg.CheckInPerStaff, perIp, window, sharedStoreEnabled);
        Add(options, AdmissionRateLimitPolicies.OfflineSync,
            cfg.OfflineSyncPerStaff, perIp, window, sharedStoreEnabled);
        Add(options, AdmissionRateLimitPolicies.OfflineStatus,
            cfg.OfflineStatusPerStaff, perIp, window, sharedStoreEnabled);

        // Preserve the Booking rejection handler while mapping Admission store failures to 503.
        var previousOnRejected = options.OnRejected;
        options.OnRejected = async (rejected, cancellationToken) =>
        {
            if (rejected.Lease.TryGetMetadata(AdmissionRateLimitMetadata.StoreUnavailable, out var unavailable)
                && unavailable is true)
            {
                await ApiProblem.WriteAsync(
                    rejected.HttpContext,
                    StatusCodes.Status503ServiceUnavailable,
                    BusinessErrorCodes.DependencyUnavailable,
                    "Admission rate limiting is temporarily unavailable.");
                return;
            }

            if (previousOnRejected is not null)
                await previousOnRejected(rejected, cancellationToken);
        };
    }

    private static void Add(
        RateLimiterOptions options,
        string policy,
        int configuredStaffLimit,
        int perIp,
        TimeSpan window,
        bool sharedStoreEnabled)
    {
        var perStaff = configuredStaffLimit > 0 ? configuredStaffLimit : 30;
        options.AddPolicy(policy, httpContext =>
        {
            var staffId = httpContext.RequestServices.GetService<ICurrentUserContext>()?.UserId;
            var isAuthenticated = staffId is Guid;
            var scope = isAuthenticated ? "staff" : "ip";
            var partitionKey = staffId is Guid id
                ? id.ToString("N")
                : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var permitLimit = isAuthenticated ? perStaff : perIp;

            if (!sharedStoreEnabled)
            {
                return RateLimitPartition.GetFixedWindowLimiter(
                    scope + ":" + partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = window,
                        QueueLimit = 0,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                    });
            }

            return RateLimitPartition.Get(
                scope + ":" + partitionKey,
                _ => new PostgresAdmissionRateLimiter(
                    httpContext.RequestServices.GetRequiredService<PostgresAdmissionRateLimitStore>(),
                    httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("AdmissionRateLimiter"),
                    policy,
                    scope,
                    partitionKey,
                    permitLimit,
                    window));
        });
    }
}

public static class AdmissionRateLimitMetadata
{
    public const string StoreUnavailable = "ticketing.admission.rate-limit-store-unavailable";
}

internal sealed class PostgresAdmissionRateLimiter(
    PostgresAdmissionRateLimitStore store,
    ILogger logger,
    string policy,
    string scope,
    string partitionKey,
    int permitLimit,
    TimeSpan window) : RateLimiter
{
    public override TimeSpan? IdleDuration => window;

    public override RateLimiterStatistics GetStatistics() => new();

    protected override RateLimitLease AttemptAcquireCore(int leaseCount) => new AdmissionLease(false, null);

    protected override async ValueTask<RateLimitLease> AcquireAsyncCore(
        int leaseCount, CancellationToken cancellationToken)
    {
        if (leaseCount != 1)
            return new AdmissionLease(false, null);

        try
        {
            var decision = await store.ConsumeAsync(
                policy, scope, partitionKey, permitLimit, window, cancellationToken);
            return new AdmissionLease(decision.Allowed, decision.RetryAfter);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            logger.LogError(ex, "Shared Admission rate limit store failed; rejecting request.");
            return AdmissionLease.StoreUnavailable;
        }
    }
}

internal sealed class AdmissionLease(bool acquired, TimeSpan? retryAfter, bool storeUnavailable = false)
    : RateLimitLease
{
    private static readonly string[] RetryAfterNames = [MetadataName.RetryAfter.Name];
    private static readonly string[] UnavailableNames = [AdmissionRateLimitMetadata.StoreUnavailable];
    public static AdmissionLease StoreUnavailable { get; } = new(false, null, true);

    public override bool IsAcquired => acquired;

    public override IEnumerable<string> MetadataNames =>
        storeUnavailable ? UnavailableNames : retryAfter.HasValue ? RetryAfterNames : Array.Empty<string>();

    public override bool TryGetMetadata(string metadataName, out object? metadata)
    {
        if (storeUnavailable && metadataName == AdmissionRateLimitMetadata.StoreUnavailable)
        {
            metadata = true;
            return true;
        }

        if (retryAfter.HasValue && metadataName == MetadataName.RetryAfter.Name)
        {
            metadata = retryAfter.Value;
            return true;
        }

        metadata = null;
        return false;
    }
}
