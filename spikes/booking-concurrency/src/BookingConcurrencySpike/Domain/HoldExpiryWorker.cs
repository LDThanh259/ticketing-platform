using BookingConcurrencySpike.Data;
using Npgsql;

namespace BookingConcurrencySpike.Domain;

public sealed class HoldExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<HoldExpiryWorker> logger) : BackgroundService
{
    private readonly bool _enabled = configuration.GetValue("HoldExpiry:Enabled", false);
    private readonly int _batchSize = configuration.GetValue("HoldExpiry:BatchSize", 250);
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(
        configuration.GetValue("HoldExpiry:IntervalSeconds", 15));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            logger.LogInformation("Hold expiry worker is disabled.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var expired = await ExpireOnceAsync(stoppingToken);
                logger.LogInformation("Expired {ExpiredCount} held inventory rows.", expired);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Hold expiry batch failed.");
            }

            await Task.Delay(_interval, stoppingToken);
        }
    }

    public async Task<int> ExpireOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SpikeDb>();

        await using var conn = (NpgsqlConnection)await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var expiredInventory = await SpikeDb.ExpireHeldInventoryBatchAsync(conn, tx, _batchSize);
        await SpikeDb.ExpireHoldsBatchAsync(conn, tx, _batchSize);

        await tx.CommitAsync(ct);
        return expiredInventory;
    }
}
