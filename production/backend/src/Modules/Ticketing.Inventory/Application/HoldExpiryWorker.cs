using Microsoft.Extensions.Hosting;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;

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
                InventoryExpiryMetrics.RecordSweepFailure("seat");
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
            var dbNow = await InventoryDatabaseClock.ReadUtcNowAsync(configuration, ct);
            released = await service.ReleaseExpiredBatchAsync(_batchSize, dbNow, ct);
            total += released;
            InventoryExpiryMetrics.MarkSweepCompleted("seat");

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

internal static class InventoryDatabaseClock
{
    public static async Task<DateTime> ReadUtcNowAsync(IConfiguration configuration, CancellationToken ct)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString)) return DateTime.UtcNow;

        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new Npgsql.NpgsqlCommand("SELECT NOW()", connection);
        var value = (DateTime)(await command.ExecuteScalarAsync(ct)
            ?? throw new InvalidOperationException("Postgres did not return its current time."));
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
