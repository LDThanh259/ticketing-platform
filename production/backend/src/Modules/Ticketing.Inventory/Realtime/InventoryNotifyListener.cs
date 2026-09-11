using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ticketing.Inventory.Application;

namespace Ticketing.Inventory.Realtime;

/// <summary>
/// BackgroundService chạy trên MỖI instance API: LISTEN kênh "inventory_availability"
/// trên connection riêng, sống suốt vòng đời app. Nhận NOTIFY → deserialize payload
/// → <see cref="IAvailabilityRealtimePublisher"/> (SignalR group theo show).
///
/// NOTIFY chỉ deliver sau commit nên publisher luôn chạy SAU khi transaction đã lưu —
/// cấm mọi đường gửi SignalR trước commit (đề án §10).
///
/// Trong deployment nhiều instance, Postgres NOTIFY fan-out tới listener của mọi
/// instance; mỗi instance chỉ gửi cho các SignalR connection nằm trên nó.
/// KHÔNG giả định group state dùng chung in-memory giữa các instance (đề án §3/§6).
///
/// Tự reconnect sau 5s nếu connection rớt (NOTIFY trong khoảng rớt bị mất — chấp nhận,
/// client phục hồi bằng snapshot REST). Publisher/queue được tạo MỘT lần trong
/// ExecuteAsync nên reconnect không nhân bản subscription hay publisher (đề án §7).
/// </summary>
public sealed class InventoryNotifyListener(
    IConfiguration configuration,
    IAvailabilityRealtimePublisher publisher,
    ILogger<InventoryNotifyListener> logger) : BackgroundService
{
    private readonly string _connectionString = configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required for InventoryNotifyListener.");

    /// <summary>
    /// Queue nội bộ: event handler của Npgsql là sync — payload được đẩy vào channel,
    /// task publish riêng xử lý tuần tự. Giữ vòng LISTEN không bị chặn bởi network I/O
    /// của SignalR send, và tránh async-void từ event handler.
    /// </summary>
    private readonly Channel<string> _pendingNotifications =
        Channel.CreateBounded<string>(new BoundedChannelOptions(
            Math.Max(1, configuration.GetValue("Inventory:NotifyQueueCapacity", 10_000)))
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var publishTask = PublishLoopAsync(stoppingToken);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var conn = new NpgsqlConnection(_connectionString);
                    await conn.OpenAsync(stoppingToken);

                    conn.Notification += (_, e) =>
                    {
                        if (!_pendingNotifications.Writer.TryWrite(e.Payload))
                        {
                            logger.LogWarning(
                                "Inventory notify queue is full; clients must recover through snapshot.");
                        }
                    };

                    await using (var cmd = new NpgsqlCommand(
                        $"LISTEN {AvailabilityNotifier.ChannelName}", conn))
                    {
                        await cmd.ExecuteNonQueryAsync(stoppingToken);
                    }

                    logger.LogInformation(
                        "Inventory notify listener started on channel {Channel} (instance {InstanceId}).",
                        AvailabilityNotifier.ChannelName, SignalRAvailabilityPublisher.InstanceId);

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
        }
        finally
        {
            // Dừng publish loop và drain phần còn lại của queue khi shutdown/reconnect-free exit.
            _pendingNotifications.Writer.TryComplete();
            try
            {
                await publishTask;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // shutdown bình thường
            }
        }

        logger.LogInformation("Inventory notify listener stopped.");
    }

    /// <summary>Drain queue và publish từng notification (tuần tự — giữ thứ tự NOTIFY).</summary>
    private async Task PublishLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var payload in _pendingNotifications.Reader.ReadAllAsync(ct))
            {
                await PublishNotificationAsync(payload, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // cancellation bình thường khi stop
        }
    }

    /// <summary>
    /// Deserialize một NOTIFY payload và đẩy vào publisher. Payload JSON lỗi KHÔNG được
    /// làm chết listener (log rồi bỏ qua — đề án §7); lỗi publish đã best-effort bên trong.
    /// Internal để unit test trực tiếp đường parse→publisher.
    /// </summary>
    internal async Task PublishNotificationAsync(string payload, CancellationToken ct)
    {
        List<AvailabilityChangedPayload>? changes;
        try
        {
            changes = JsonSerializer.Deserialize<List<AvailabilityChangedPayload>>(payload);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex,
                "Failed to deserialize inventory availability notification payload (instance {InstanceId}).",
                SignalRAvailabilityPublisher.InstanceId);
            return;
        }

        if (changes is not { Count: > 0 })
        {
            return;
        }

        await publisher.PublishAsync(changes, ct);
    }
}
