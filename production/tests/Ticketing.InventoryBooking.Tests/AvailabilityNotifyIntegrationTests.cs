using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 5 — integration test toàn chuỗi Postgres NOTIFY:
/// AvailabilityNotifier (trong transaction) → pg_notify → InventoryNotifyListener (LISTEN)
/// → IAvailabilityBroadcaster → subscriber nhận payload.
/// Xác nhận đúng ngữ nghĩa "NOTIFY chỉ deliver sau commit": notify trong transaction
/// rồi rollback → subscriber KHÔNG nhận.
/// </summary>
public class AvailabilityNotifyIntegrationTests : IAsyncLifetime
{
    private readonly string _connectionString =
        (Environment.GetEnvironmentVariable("TICKETING_INV_TEST_DB")
        ?? "Host=localhost;Port=5432;Database=ticketing_inv_test;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=20;Connection Idle Lifetime=60";

    private InventoryNotifyListener? _listener;
    private CancellationTokenSource? _listenerCts;
    private InventoryNotifyListener? _listenerB;
    private CancellationTokenSource? _listenerB_Cts;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_listenerB is not null)
        {
            await _listenerB.StopAsync(CancellationToken.None);
        }
        _listenerB_Cts?.Cancel();
        _listenerB_Cts?.Dispose();
        _listenerB = null;

        if (_listener is not null)
        {
            await _listener.StopAsync(CancellationToken.None);
        }
        _listenerCts?.Cancel();
        _listenerCts?.Dispose();
        _listener = null;
    }

    private InventoryDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(_connectionString).Options);

    [Fact]
    public async Task Notify_AfterCommit_SubscriberReceives()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var reader = broadcaster.Subscribe(showId);

        await StartListenerAsync(broadcaster);

        var dbNow = DateTime.UtcNow;
        var payload = new AvailabilityChangedPayload(
            showId, "Bucket", Guid.NewGuid(), "Held", 99, dbNow.Ticks);

        // Notify trong transaction rồi COMMIT → subscriber nhận
        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.CommitAsync();
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var received = await reader.ReadAsync(cts.Token);
        Assert.Equal(payload.TargetId, received.TargetId);
        Assert.Equal(payload.AvailableCount, received.AvailableCount);
    }

    [Fact]
    public async Task Notify_ThenRollback_SubscriberDoesNotReceive()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var reader = broadcaster.Subscribe(showId);

        await StartListenerAsync(broadcaster);

        var payload = new AvailabilityChangedPayload(
            showId, "Seat", Guid.NewGuid(), "Held", null, 1);

        // Notify trong transaction rồi ROLLBACK → NOTIFY không deliver → subscriber KHÔNG nhận
        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.RollbackAsync();
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await reader.ReadAsync(cts.Token);
        });
    }

    [Fact]
    public async Task Chunk_SeatsExceedingNotifyLimit_StillDelivered()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var reader = broadcaster.Subscribe(showId);

        await StartListenerAsync(broadcaster);

        // 500 seats → payload JSON vượt 8000B → AvailabilityNotifier phải chunk thành nhiều NOTIFY
        var changes = Enumerable.Range(0, 500)
            .Select(i => new AvailabilityChangedPayload(
                showId, "Seat", Guid.NewGuid(), "Held", null, i))
            .ToList();

        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync(changes, CancellationToken.None);
            await tx.CommitAsync();
        }

        // Subscriber phải nhận đủ 500 payload (qua nhiều NOTIFY chunk)
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var received = new List<AvailabilityChangedPayload>();
        while (received.Count < 500)
        {
            received.Add(await reader.ReadAsync(cts.Token));
        }

        Assert.Equal(500, received.Count);
        Assert.Equal(500, received.Select(r => r.TargetId).Distinct().Count());
    }

    [Fact]
    public async Task CrossInstance_NotifyFromInstanceA_SubscriberOnInstanceBReceives()
    {
        // Giả lập 2 instance API độc lập (spec §10): mỗi instance có listener + broadcaster riêng,
        // KHÔNG share state, chỉ nối với nhau qua Postgres LISTEN/NOTIFY.
        var broadcasterA = new InMemoryAvailabilityBroadcaster();
        var broadcasterB = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var readerOnB = broadcasterB.Subscribe(showId);

        // Instance A: listener A
        await StartListenerAsync(broadcasterA);
        // Instance B: listener B (instance riêng — StartListenerAsync tạo listener mới với broadcasterB)
        _listenerB = CreateListener(broadcasterB);
        _listenerB_Cts = new CancellationTokenSource();
        await _listenerB.StartAsync(_listenerB_Cts.Token);
        await Task.Delay(1500); // đợi cả 2 listener LISTEN xong

        // Giao dịch xảy ra ở "instance A" — ghi NOTIFY qua connection riêng của A
        var payload = new AvailabilityChangedPayload(
            showId, "Seat", Guid.NewGuid(), "Held", null, 7);

        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.CommitAsync();
        }

        // Client subscribe vào instance B phải nhận được update
        // (dù giao dịch xảy ra ở A — đi qua Postgres, không phải in-process)
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var received = await readerOnB.ReadAsync(cts.Token);
        Assert.Equal(payload.TargetId, received.TargetId);
        Assert.Equal(payload.Version, received.Version);
    }

    [Fact]
    public async Task CrossInstance_RollbackOnA_NoDeliveryToB()
    {
        var broadcasterA = new InMemoryAvailabilityBroadcaster();
        var broadcasterB = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var readerOnB = broadcasterB.Subscribe(showId);

        await StartListenerAsync(broadcasterA);
        _listenerB = CreateListener(broadcasterB);
        _listenerB_Cts = new CancellationTokenSource();
        await _listenerB.StartAsync(_listenerB_Cts.Token);
        await Task.Delay(1500);

        var payload = new AvailabilityChangedPayload(
            showId, "Seat", Guid.NewGuid(), "Held", null, 8);

        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.RollbackAsync();
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await readerOnB.ReadAsync(cts.Token);
        });
    }

    private InventoryNotifyListener CreateListener(IAvailabilityBroadcaster broadcaster)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = _connectionString
            })
            .Build();

        return new InventoryNotifyListener(
            config, broadcaster, NullLogger<InventoryNotifyListener>.Instance);
    }

    private async Task StartListenerAsync(IAvailabilityBroadcaster broadcaster)
    {
        if (_listener is not null)
            return;

        _listener = CreateListener(broadcaster);
        _listenerCts = new CancellationTokenSource();
        await _listener.StartAsync(_listenerCts.Token);

        // Đợi listener thực sự LISTEN xong (open + LISTEN command) trước khi notify
        await Task.Delay(1500);
    }
}
