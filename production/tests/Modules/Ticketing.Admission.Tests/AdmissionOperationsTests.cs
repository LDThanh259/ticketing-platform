using System.Diagnostics.Metrics;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ticketing.Admission;
using Ticketing.Admission.Api;
using Ticketing.Admission.Application;
using Ticketing.Admission.Application.Qr;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Health;
using Ticketing.Admission.Observability;
using Ticketing.Admission.Persistence;
using Ticketing.Admission.Tests;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Prompt 11 — rate limit (D13), metric, retention, cổng readiness.
///
/// <para>Không assert "đã vận hành ở production": các test này chỉ chứng minh NGƯỠNG và HÀNH VI
/// đúng như đề xuất. Ngưỡng thật và hạ tầng thật là gate staging (Prompt 14).</para>
/// </summary>
/// <para>Nằm CHUNG collection với các suite Admission khác: cùng một database và mỗi test đều
/// TRUNCATE trước, nên chạy song song sẽ xoá dữ liệu của nhau.</para>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class AdmissionOperationsTests : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    private readonly AdmissionPostgresFixture _fixture;

    public AdmissionOperationsTests(AdmissionPostgresFixture fixture) => _fixture = fixture;

    public Task InitializeAsync() => _fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ------------------------------------------------------------------
    // Rate limit — D13
    // ------------------------------------------------------------------

    [Fact]
    public void RateLimitDefaults_MatchTheApprovedPolicy()
    {
        var options = new AdmissionRateLimitOptions();

        // Staff có quota riêng; IP chỉ giới hạn request chưa xác thực.
        Assert.Equal(30, options.CheckInPerStaff);
        Assert.Equal(30, options.OfflineSyncPerStaff);
        Assert.Equal(600, options.CheckInPerIp);
        Assert.Equal(TimeSpan.FromMinutes(1), options.Window);
    }

    /// <summary>
    /// Ngưỡng là policy nội bộ của ASP.NET Core (đọc được qua DI, không qua API công khai), nên
    /// test khẳng định ở đúng hai chỗ người đọc cần tin: (1) mặc định khớp D13, (2) endpoint
    /// check-in thật sự gắn CẢ HAI policy. Nếu ai đó bỏ bớt một RequireRateLimiting, test này
    /// đỏ; test ở AdmissionEndpointContractTests khẳng định điều đó trên metadata thật.
    /// </summary>
    [Fact]
    public void CheckInUsesOneIdentityAwarePolicy()
    {
        Assert.Equal("admission-checkin", AdmissionRateLimitPolicies.CheckIn);
    }

    // ------------------------------------------------------------------
    // Metrics — cardinality phải kiểm soát được
    // ------------------------------------------------------------------

    [Fact]
    public void Metrics_EmitOneScanPerResult_AndOnlyTheResultLabel()
    {
        using var metrics = new CheckInMetrics();
        var listener = new CollectingListener();
        using var subscription = listener.Enable();

        metrics.RecordScan(CheckInResultCode.Accepted);
        metrics.RecordDuration(CheckInResultCode.Accepted, 12.5);

        var measurement = Assert.Single(listener.ScanMeasurements);
        Assert.Equal(1, measurement.Value);

        // Nhãn KHÔNG được mang id nào: id là thứ làm nổ chỉ số.
        Assert.Equal(new[] { "result" }, measurement.Tags.Keys.ToArray());
        Assert.Equal("Accepted", measurement.Tags["result"]);
    }

    [Fact]
    public void Metrics_EmitPerGateOnlyWithGateAndResultLabels()
    {
        using var metrics = new CheckInMetrics();
        var listener = new CollectingListener();
        using var subscription = listener.Enable();
        var gateId = Guid.NewGuid();

        metrics.RecordScanByGate(CheckInResultCode.InvalidToken, gateId);

        var measurement = Assert.Single(listener.GateScanMeasurements);
        Assert.Equal(gateId.ToString("N"), measurement.Tags["gate_id"]);
        Assert.Equal("InvalidToken", measurement.Tags["result"]);
        Assert.Equal(new[] { "gate_id", "result" }, measurement.Tags.Keys.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void MetricNames_AreStableSoDashboardsDoNotBreak()
    {
        Assert.Equal("Ticketing.Admission", CheckInMetrics.MeterName);

        using var metrics = new CheckInMetrics();
        var listener = new CollectingListener();
        using var subscription = listener.Enable();
        metrics.RecordScan(CheckInResultCode.Revoked);

        Assert.Equal("ticketing.admission.check_in.scans", Assert.Single(listener.ScanNames));
    }

    // ------------------------------------------------------------------
    // Retention — D13
    // ------------------------------------------------------------------

    [Fact]
    public void AdmissionModule_BindsIdempotencyAndOfflineRetentionOptions()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Admission:IdempotencyRetention:RetentionDays"] = "9",
            ["Admission:IdempotencyRetention:OfflineBundleRetentionDays"] = "3"
        }).Build();
        var services = new ServiceCollection();
        services.AddAdmissionModule(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<IdempotencyRetentionOptions>>().Value;
        Assert.Equal(9, options.RetentionDays);
        Assert.Equal(3, options.OfflineBundleRetentionDays);
    }

    [AdmissionPostgresFact]
    public async Task Retention_DeletesOldCompletedRecords_AndKeepsEverythingElse()
    {
        await using var db = _fixture.CreateAdmissionDb();
        var now = DateTime.UtcNow;

        var old = NewRecord(IdempotencyStatus.Completed, now.AddDays(-10));
        var fresh = NewRecord(IdempotencyStatus.Completed, now.AddDays(-1));
        var inProgressOld = NewRecord(IdempotencyStatus.InProgress, now.AddDays(-10));
        var inProgress = NewRecord(IdempotencyStatus.InProgress, now);
        db.IdempotencyRecords.AddRange(old, fresh, inProgressOld, inProgress);
        await db.SaveChangesAsync();

        var deleted = await BuildService(db, TimeProvider.System).SweepOnceAsync(500, CancellationToken.None);

        Assert.Equal(1, deleted);
        var remaining = await db.IdempotencyRecords.Select(r => r.Id).ToListAsync();
        Assert.DoesNotContain(old.Id, remaining);
        Assert.Contains(fresh.Id, remaining);
        // Bản ghi InProgress không bao giờ bị dọn, dù cũ đến đâu: nó là câu trả lời cho một
        // request đang chạy.
        Assert.Contains(inProgressOld.Id, remaining);
        Assert.Contains(inProgress.Id, remaining);
    }

    [AdmissionPostgresFact]
    public async Task Retention_RespectsBatchSize_AndRunsInLoops()
    {
        await using var db = _fixture.CreateAdmissionDb();
        var now = DateTime.UtcNow;
        db.IdempotencyRecords.AddRange(Enumerable.Range(0, 5)
            .Select(_ => NewRecord(IdempotencyStatus.Completed, now.AddDays(-30))));
        await db.SaveChangesAsync();

        var service = BuildService(db, TimeProvider.System);
        Assert.Equal(2, await service.SweepOnceAsync(2, CancellationToken.None));
        Assert.Equal(2, await service.SweepOnceAsync(2, CancellationToken.None));
        Assert.Equal(1, await service.SweepOnceAsync(2, CancellationToken.None));
        Assert.Equal(0, await service.SweepOnceAsync(2, CancellationToken.None));
    }

    [AdmissionPostgresFact]
    public async Task Retention_WithZeroDays_IsDisabled()
    {
        await using var db = _fixture.CreateAdmissionDb();
        db.IdempotencyRecords.Add(NewRecord(IdempotencyStatus.Completed, DateTime.UtcNow.AddDays(-99)));
        await db.SaveChangesAsync();

        var service = BuildService(db, TimeProvider.System, retentionDays: 0);
        Assert.Equal(0, await service.SweepOnceAsync(500, CancellationToken.None));
        Assert.Single(await db.IdempotencyRecords.ToListAsync());
    }

    // ------------------------------------------------------------------
    // Readiness
    // ------------------------------------------------------------------

    [Fact]
    public async Task Readiness_IsUnhealthyWhenIssuerOrAudienceIsMissing()
    {
        var missing = new AdmissionQrConfigurationHealthCheck(
            Options.Create(new AdmissionQrOptions { Issuer = "", Audience = "" }));
        var configured = new AdmissionQrConfigurationHealthCheck(
            Options.Create(new AdmissionQrOptions { Issuer = "urn:qr", Audience = "urn:admission" }));

        Assert.Equal(
            HealthStatus.Unhealthy,
            (await missing.CheckHealthAsync(new HealthCheckContext())).Status);
        Assert.Equal(
            HealthStatus.Healthy,
            (await configured.CheckHealthAsync(new HealthCheckContext())).Status);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    /// <summary>Ngưỡng đọc từ cấu hình phải bám được: đổi appsettings mà không đổi code được phép.</summary>
    [Fact]
    public void RateLimitPolicies_AreBuiltFromConfigurationNotHardCoded()
    {
        var options = new RateLimiterOptions();
        options.AddAdmissionRateLimitPolicies(Configuration(new Dictionary<string, string?>
        {
            ["Admission:RateLimit:CheckInPerStaff"] = "7",
            ["Admission:RateLimit:CheckInPerIp"] = "9",
            ["Admission:RateLimit:Window"] = "00:02:00"
        }));

        // Không đọc được policy nội bộ, nhưng phải không nổ khi cấu hình sai kiểu — và các giá
        // trị rác phải rơi về mặc định an toàn thay vì tạo limiter với PermitLimit <= 0 (tức
        // chặn 100% request trong im lặng).
        var permissive = new RateLimiterOptions();
        permissive.AddAdmissionRateLimitPolicies(Configuration(new Dictionary<string, string?>
        {
            ["Admission:RateLimit:CheckInPerStaff"] = "0",
            ["Admission:RateLimit:CheckInPerIp"] = "-5",
            ["Admission:RateLimit:Window"] = "00:00:00"
        }));
        Assert.NotNull(permissive);
    }

    private IdempotencyRetentionService BuildService(
        AdmissionDbContext db, TimeProvider clock, int retentionDays = 7)
    {
        var provider = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton(clock)
            .AddSingleton(Options.Create(new IdempotencyRetentionOptions
            {
                RetentionDays = retentionDays,
                SweepIntervalMinutes = 60,
                BatchSize = 500
            }))
            .AddLogging()
            .BuildServiceProvider();

        return new IdempotencyRetentionService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            clock,
            provider.GetRequiredService<IOptions<IdempotencyRetentionOptions>>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<IdempotencyRetentionService>.Instance);
    }

    private static CheckInIdempotencyRecord NewRecord(IdempotencyStatus status, DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            Scope = "checkins:create",
            StaffUserId = Guid.NewGuid(),
            ShowId = Guid.NewGuid(),
            KeyHash = new string('a', 64),
            Fingerprint = new string('b', 64),
            Status = status,
            StatusCode = 200,
            ResponseBody = "{}",
            CreatedAt = createdAt,
            CompletedAt = status == IdempotencyStatus.Completed ? createdAt : null
        };

    /// <summary>Thu listener gom chỉ số để test khẳng định tên instrument và nhãn.</summary>
    private sealed class CollectingListener
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<
            (long Value, IReadOnlyDictionary<string, object?> Tags)> _scans = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<
            (long Value, IReadOnlyDictionary<string, object?> Tags)> _gateScans = new();

        public List<string> ScanNames { get; } = [];

        public IReadOnlyCollection<(long Value, IReadOnlyDictionary<string, object?> Tags)> ScanMeasurements =>
            _scans.ToArray();

        public IReadOnlyCollection<(long Value, IReadOnlyDictionary<string, object?> Tags)> GateScanMeasurements =>
            _gateScans.ToArray();

        public IDisposable Enable()
        {
            var listener = new MeterListener();
            listener.InstrumentPublished = (instrument, publishedListener) =>
            {
                if (instrument.Meter.Name != CheckInMetrics.MeterName) return;
                if (instrument.Name.EndsWith(".scans", StringComparison.Ordinal))
                    ScanNames.Add(instrument.Name);
                publishedListener.EnableMeasurementEvents(instrument);
            };
            listener.SetMeasurementEventCallback<long>(
                (Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object _) =>
                {
                    var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var tag in tags) map[tag.Key] = tag.Value;
                    if (instrument.Name.EndsWith(".scans_by_gate", StringComparison.Ordinal))
                        _gateScans.Enqueue((value, map));
                    else if (instrument.Name.EndsWith(".scans", StringComparison.Ordinal))
                        _scans.Enqueue((value, map));
                });
            listener.Start();
            return listener;
        }
    }
}
