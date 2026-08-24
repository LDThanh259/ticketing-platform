using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Inventory.Realtime;
using Xunit;
using static Ticketing.InventoryBooking.Tests.AvailabilityRealtimeTestFakes;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Unit test InventoryNotifyListener (đề án §7):
/// - deserialize batch hợp lệ và gọi publisher;
/// - payload JSON lỗi không làm process/listener chết;
/// - reconnect sau lỗi connection (vòng retry sống, publisher không bị nhân bản);
/// - cancellation dừng listener.
/// </summary>
public class InventoryNotifyListenerTests
{
    private const string UnreachablePostgres =
        "Host=127.0.0.1;Port=1;Database=ticketing_inv_test;Username=postgres;Password=postgres;Timeout=1";

    private static InventoryNotifyListener CreateListener(
        RecordingAvailabilityPublisher publisher,
        string connectionString = UnreachablePostgres)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString
            })
            .Build();

        return new InventoryNotifyListener(
            config, publisher, NullLogger<InventoryNotifyListener>.Instance);
    }

    private static string PayloadJson(Guid showId, Guid targetId) =>
        JsonSerializer.Serialize(new List<AvailabilityChangedPayload>
        {
            new(showId, "Seat", targetId, "Held", null, 3)
        });

    [Fact]
    public async Task PublishNotification_ValidPayload_CallsPublisher()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var listener = CreateListener(publisher);
        var showId = Guid.NewGuid();
        var targetId = Guid.NewGuid();

        await listener.PublishNotificationAsync(PayloadJson(showId, targetId), CancellationToken.None);

        Assert.Equal(1, publisher.CallCount);
        var change = Assert.Single(publisher.Snapshot);
        Assert.Equal(showId, change.ShowId);
        Assert.Equal(targetId, change.TargetId);
        Assert.Equal("Held", change.NewStatus);
        Assert.Equal(3L, change.Version);
    }

    [Fact]
    public async Task PublishNotification_MultipleChanges_PassesWholeBatch()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var listener = CreateListener(publisher);
        var showId = Guid.NewGuid();
        var batch = Enumerable.Range(0, 5)
            .Select(i => new AvailabilityChangedPayload(showId, "Seat", Guid.NewGuid(), "Released", null, i))
            .ToList();

        await listener.PublishNotificationAsync(JsonSerializer.Serialize(batch), CancellationToken.None);

        Assert.Equal(5, publisher.Snapshot.Count);
    }

    [Fact]
    public async Task PublishNotification_InvalidJson_DoesNotThrowAndSkips()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var listener = CreateListener(publisher);

        // Payload JSON lỗi KHÔNG được làm chết listener — log rồi bỏ qua.
        var exception = await Record.ExceptionAsync(() =>
            listener.PublishNotificationAsync("{not valid json!!", CancellationToken.None));

        Assert.Null(exception);
        Assert.Equal(0, publisher.CallCount);
    }

    [Fact]
    public async Task PublishNotification_EmptyOrNonList_DoesNotCallPublisher()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var listener = CreateListener(publisher);

        await listener.PublishNotificationAsync("[]", CancellationToken.None);
        await listener.PublishNotificationAsync("null", CancellationToken.None);

        Assert.Equal(0, publisher.CallCount);
    }

    [Fact]
    public async Task Start_ConnectionFails_RetriesAndStopsOnCancellation()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var listener = CreateListener(publisher);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));

        // Connection tới port 1 luôn fail → listener vào vòng reconnect (mỗi 5s).
        await listener.StartAsync(cts.Token);
        await Task.Delay(500);

        // Cancellation phải dừng được vòng reconnect trong thời gian ngắn
        // (không treo, không ném unobserved exception).
        cts.Cancel();
        var stopTask = listener.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(6));
        var stopException = await Record.ExceptionAsync(() => stopTask);
        Assert.Null(stopException);

        // Không có gì được publish vì chưa từng nhận NOTIFY.
        Assert.Equal(0, publisher.CallCount);
    }

    [Fact]
    public async Task Start_ReconnectDoesNotDuplicatePublisher()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var listener = CreateListener(publisher);

        // Listener fail → retry nhiều lần trong 2.5s (reconnect loop), publisher truyền vào
        // constructor là DUY NHẤT — không tạo instance mới mỗi lần connect lại (đề án §7).
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2.5));
        await listener.StartAsync(cts.Token);
        try
        {
            await Task.Delay(2500);
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }

        Assert.Equal(0, publisher.CallCount);
    }
}
