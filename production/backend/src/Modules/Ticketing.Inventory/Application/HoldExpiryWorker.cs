using Microsoft.Extensions.Hosting;
using Ticketing.Inventory.Application;

namespace Ticketing.Inventory.Application;

/// <summary>
/// F1 fix — worker quét hold hết hạn (trước đây <see cref="IInventoryReservationService.ReleaseExpiredBatchAsync"/>
/// tồn tại nhưng KHÔNG có caller nào -> ghế Held hết hạn không được reclaim chủ động,
/// GA capacity rò rỉ). Chu kỳ 10-15s: đủ ngắn so với hold TTL 15 phút, đủ dài để
/// không tranh chấp liên tục với luồng hold.
///
/// Mỗi cycle: lặp batch nhỏ (<see cref="_batchSize"/>) tới khi hết backlog trong lần chạy —
/// batch nhỏ tránh khoá nhiều row lâu và chống timeout khi lần đầu bật worker gặp
/// backlog lớn tích tụ. Nhường CPU 50ms giữa các batch.
/// </summary>
public sealed class HoldExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<HoldExpiryWorker> logger) : BackgroundService
{
    private readonly int _intervalSeconds = configuration.GetValue("Inventory:ExpirySweepIntervalSeconds", 10);
    private readonly int _batchSize = configuration.GetValue("Inventory:ExpirySweepBatchSize", 500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Hold expiry sweep started (interval={IntervalSeconds}s, batchSize={BatchSize}).",
            _intervalSeconds, _batchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var total = await RunSweepCycleAsync(stoppingToken);
                if (total > 0)
                {
                    logger.LogInformation("Hold expiry sweep released {Total} expired holds.", total);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Hold expiry sweep cycle failed; will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), stoppingToken);
        }
    }

    /// <summary>
    /// Một cycle sweep: lặp <see cref="ReleaseExpiredBatchAsync"/> theo batch cho tới hết
    /// backlog. Public để test gọi trực tiếp không phải đợi interval.
    /// </summary>
    internal async Task<int> RunSweepCycleAsync(CancellationToken ct)
    {
        var total = 0;
        int released;
        do
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IInventoryReservationService>();
            // dbNow = UtcNow của worker: lệch vài trăm ms so với DB clock không ảnh hưởng
            // TTL 15 phút (CreateHold dùng SELECT NOW() chỉ để nhất quán expiresAt ghi xuống).
            released = await service.ReleaseExpiredBatchAsync(_batchSize, DateTime.UtcNow, ct);
            total += released;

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
