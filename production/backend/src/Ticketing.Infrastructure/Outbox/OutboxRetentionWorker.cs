using System.Diagnostics;
using Microsoft.Extensions.Hosting;

namespace Ticketing.Infrastructure.Outbox;

public sealed class OutboxRetentionWorker(
    IConfiguration configuration, IOutboxRepository repository, ILogger<OutboxRetentionWorker> logger) : BackgroundService
{
    private readonly bool _enabled = configuration.GetValue("Outbox:Retention:Enabled", false);
    private readonly int _days = PublishedDays(configuration);
    private readonly int _batchSize = Math.Clamp(configuration.GetValue("Outbox:Retention:BatchSize", 500), 1, 1000);
    private readonly int _maxBatches = Math.Clamp(configuration.GetValue("Outbox:Retention:MaxBatchesPerRun", 10), 1, 100);
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Outbox:Retention:IntervalSeconds", 3600)));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox retention failed; next run in {Interval}.", _interval);
            }
            try { await Task.Delay(_interval, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        if (!_enabled) return 0;
        var started = Stopwatch.GetTimestamp();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-_days);
        var total = 0;
        try
        {
            for (var batch = 0; batch < _maxBatches; batch++)
            {
                ct.ThrowIfCancellationRequested();
                var deleted = await repository.DeletePublishedBeforeAsync(cutoff, _batchSize, ct);
                total += deleted;
                OutboxMetrics.RetentionDeleted.Add(deleted);
                if (deleted < _batchSize) break;
            }
            logger.LogInformation("Outbox retention deleted {Count} published messages before {Cutoff}.", total, cutoff);
            return total;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            OutboxMetrics.RetentionErrors.Add(1);
            throw;
        }
        finally { OutboxMetrics.RetentionDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds); }
    }

    private static int PublishedDays(IConfiguration configuration)
    {
        var days = configuration.GetValue("Outbox:Retention:PublishedDays", 30);
        if (days < 1) throw new InvalidOperationException("Outbox:Retention:PublishedDays must be positive.");
        return days;
    }
}
