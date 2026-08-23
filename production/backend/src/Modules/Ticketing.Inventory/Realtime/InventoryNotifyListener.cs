using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Realtime;

/// <summary>
/// 1 BackgroundService mỗi instance API (spec §4): LISTEN kênh "inventory_availability"
/// trên connection riêng, sống suốt vòng đời app. Nhận NOTIFY → deserialize payload →
/// đẩy vào IAvailabilityBroadcaster (in-memory, theo instance).
/// Tự reconnect sau 5s nếu connection rớt (NOTIFY bị mất trong khoảng đó — chấp nhận,
/// FE phục hồi bằng snapshot REST).
/// </summary>
public sealed class InventoryNotifyListener(
    IConfiguration configuration,
    IAvailabilityBroadcaster broadcaster,
    ILogger<InventoryNotifyListener> logger) : BackgroundService
{
    private readonly string _connectionString = configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required for InventoryNotifyListener.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync(stoppingToken);

                conn.Notification += (_, e) => HandleNotification(e.Payload);

                await using (var cmd = new NpgsqlCommand(
                    $"LISTEN {AvailabilityNotifier.ChannelName}", conn))
                {
                    await cmd.ExecuteNonQueryAsync(stoppingToken);
                }

                logger.LogInformation(
                    "Inventory notify listener started on channel {Channel}.",
                    AvailabilityNotifier.ChannelName);

                while (!stoppingToken.IsCancellationRequested)
                {
                    await conn.WaitAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "Inventory notify listener connection lost; reconnecting in 5s.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        logger.LogInformation("Inventory notify listener stopped.");
    }

    private void HandleNotification(string payload)
    {
        try
        {
            var changes = JsonSerializer.Deserialize<List<AvailabilityChangedPayload>>(payload);
            if (changes is { Count: > 0 })
            {
                broadcaster.Broadcast(changes);
            }
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Failed to deserialize inventory availability notification payload.");
        }
    }
}
