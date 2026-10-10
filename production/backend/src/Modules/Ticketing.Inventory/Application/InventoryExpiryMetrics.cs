using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

public static class InventoryExpiryMetrics
{
    private static readonly Meter Meter = new("Ticketing.Inventory");
    private static readonly ConcurrentDictionary<string, long> LastSweepByWorker = new();
    private static long _expiredHoldOldestAgeSeconds;
    private static long _activeSeatReservations;
    private static long _activeGaReservations;
    private static long _nextRefreshTimestamp;

    private static readonly Counter<long> SweepFailures = Meter.CreateCounter<long>(
        "inventory_expiry_worker_failures_total", description: "Failed expiry sweep cycles");

    public static readonly ObservableGauge<long> ExpiredHoldOldestAge = Meter.CreateObservableGauge(
        "inventory_expired_hold_oldest_age_seconds",
        () => Volatile.Read(ref _expiredHoldOldestAgeSeconds),
        unit: "s", description: "Age of the oldest expired inventory reservation not yet released");

    public static readonly ObservableGauge<long> ActiveSeatReservations = Meter.CreateObservableGauge(
        "inventory_active_seat_reservations",
        () => Interlocked.Read(ref _activeSeatReservations), unit: "reservations");

    public static readonly ObservableGauge<long> ActiveGaReservations = Meter.CreateObservableGauge(
        "inventory_active_ga_reservations",
        () => Interlocked.Read(ref _activeGaReservations), unit: "reservations");

    public static readonly ObservableGauge<long> LastSweepTimestamp = Meter.CreateObservableGauge(
        "inventory_expiry_worker_last_sweep_timestamp_seconds",
        ObserveLastSweep, unit: "s", description: "Unix timestamp of the last successful sweep cycle by worker kind");

    public static void MarkSweepCompleted(string worker) =>
        LastSweepByWorker[worker] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static void RecordSweepFailure(string worker) =>
        SweepFailures.Add(1, new KeyValuePair<string, object?>("worker", worker));

    public static async Task RefreshBacklogAsync(InventoryDbContext db, DateTime dbNow, CancellationToken ct)
    {
        var timestamp = Stopwatch.GetTimestamp();
        var next = Volatile.Read(ref _nextRefreshTimestamp);
        if (timestamp < next || Interlocked.CompareExchange(ref _nextRefreshTimestamp,
                timestamp + 30 * Stopwatch.Frequency, next) != next)
            return;

        try
        {
            var oldestSeatExpiry = await db.InventoryUnits.AsNoTracking()
                .Where(x => x.Status == InventoryUnitStatus.Held && x.HoldExpiresAt <= dbNow)
                .MinAsync(x => (DateTime?)x.HoldExpiresAt, ct);
            var oldestGaExpiry = await db.InventoryBucketHolds.AsNoTracking()
                .Where(x => !x.Released && x.ExpiresAt <= dbNow)
                .MinAsync(x => (DateTime?)x.ExpiresAt, ct);
            var oldestExpiry = new[] { oldestSeatExpiry, oldestGaExpiry }.Min();

            Interlocked.Exchange(ref _expiredHoldOldestAgeSeconds,
                oldestExpiry is null ? 0 : (long)Math.Max(0, (dbNow - oldestExpiry.Value).TotalSeconds));
            Interlocked.Exchange(ref _activeSeatReservations, await db.InventoryUnits.AsNoTracking()
                .LongCountAsync(x => x.Status == InventoryUnitStatus.Held && x.HoldExpiresAt > dbNow, ct));
            Interlocked.Exchange(ref _activeGaReservations, await db.InventoryBucketHolds.AsNoTracking()
                .LongCountAsync(x => !x.Released && x.ExpiresAt > dbNow, ct));
        }
        catch
        {
            Volatile.Write(ref _nextRefreshTimestamp, 0);
            throw;
        }
    }

    private static IEnumerable<Measurement<long>> ObserveLastSweep()
    {
        foreach (var (worker, timestamp) in LastSweepByWorker)
            yield return new Measurement<long>(timestamp, new KeyValuePair<string, object?>("worker", worker));
    }
}

public static class InventoryHoldMetrics
{
    private static readonly Meter Meter = new("Ticketing.Inventory");
    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("inventory_hold_requests_total");
    private static readonly Counter<long> Unavailable = Meter.CreateCounter<long>("inventory_hold_unavailable_total");

    public static void RecordRequest() => Requests.Add(1);

    public static void RecordUnavailable(string kind) =>
        Unavailable.Add(1, new KeyValuePair<string, object?>("kind", kind));
}
