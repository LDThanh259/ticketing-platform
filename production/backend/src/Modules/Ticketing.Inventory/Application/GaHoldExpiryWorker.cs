using Microsoft.Extensions.Hosting;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

/// <summary>
/// F1-GA fix — sweep riêng cho GA hold hết hạn, tách khỏi seat sweep
/// (<see cref="HoldExpiryWorker"/>) vì volume/tần suất GA holds có thể khác
/// seat units nhiều -> cấu hình độc lập:
///   - Inventory:GaSweepIntervalSeconds (mặc định 10)
///   - Inventory:GaSweepBatchSize       (mặc định 500)
///
/// Mỗi cycle lặp batch nhỏ tới hết backlog (chống timeout khi lần đầu bật gặp
/// backlog lớn). Idempotent nhờ cờ Released: row đã release không bị quét lại,
/// crash giữa chừng chỉ làm phần còn lại được xử lý ở lần sau.
/// </summary>
public sealed class GaHoldExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<GaHoldExpiryWorker> logger) : BackgroundService
{
    private readonly int _intervalSeconds = configuration.GetValue("Inventory:GaSweepIntervalSeconds", 10);
    private readonly int _batchSize = configuration.GetValue("Inventory:GaSweepBatchSize", 500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "GA hold expiry sweep started (interval={IntervalSeconds}s, batchSize={BatchSize}).",
            _intervalSeconds, _batchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var total = await RunSweepCycleAsync(stoppingToken);
                if (total > 0)
                {
                    logger.LogInformation(
                        "GA hold expiry sweep released {Total} expired bucket holds.", total);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                InventoryExpiryMetrics.RecordSweepFailure("ga");
                logger.LogError(ex, "GA hold expiry sweep cycle failed; will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), stoppingToken);
        }
    }

    /// <summary>Một cycle sweep GA — public/internal để test gọi trực tiếp.</summary>
    internal async Task<int> RunSweepCycleAsync(CancellationToken ct)
    {
        var total = 0;
        int released;
        do
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IInventoryReservationService>();
            var dbNow = await InventoryDatabaseClock.ReadUtcNowAsync(configuration, ct);
            released = await service.ReleaseExpiredGaBatchAsync(_batchSize, dbNow, ct);
            total += released;
            InventoryExpiryMetrics.MarkSweepCompleted("ga");

            await InventoryExpiryMetrics.RefreshBacklogAsync(
                scope.ServiceProvider.GetRequiredService<InventoryDbContext>(), dbNow, ct);

            if (released > 0)
            {
                // Nhường CPU/connection pool giữa các batch khi đang xử lý backlog lớn
                await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
            }
        }
        while (released > 0); // dừng khi batch trả về 0 (hết backlog)

        return total;
    }
}
