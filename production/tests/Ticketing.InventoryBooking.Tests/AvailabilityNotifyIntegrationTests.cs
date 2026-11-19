using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;
using Xunit;
using static Ticketing.InventoryBooking.Tests.AvailabilityRealtimeTestFakes;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Integration test toàn chuỗi Postgres NOTIFY → SignalR publisher (đề án §7):
/// AvailabilityNotifier (trong transaction) → pg_notify → InventoryNotifyListener (LISTEN)
/// → IAvailabilityRealtimePublisher → SignalR group availability:show:{showId}.
/// Xác nhận đúng ngữ nghĩa "NOTIFY chỉ deliver sau commit": notify trong transaction
/// rồi rollback → KHÔNG publish.
/// Cần Postgres thật (TICKETING_INV_TEST_DB hoặc mặc định localhost:5432).
/// </summary>
public class AvailabilityNotifyIntegrationTests : IAsyncLifetime
{
    private readonly string _applicationName = "AvailabilityNotifyTests-" + Guid.NewGuid().ToString("N");
    private readonly string _databaseName = "mvprem_notify_" + Guid.NewGuid().ToString("N");
    private readonly string _adminConnectionString;
    private readonly string _connectionString;

    private InventoryNotifyListener? _listener;
    private CancellationTokenSource? _listenerCts;
    private InventoryNotifyListener? _listenerB;
    private CancellationTokenSource? _listenerB_Cts;

    public AvailabilityNotifyIntegrationTests()
    {
        var builder = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("TICKETING_INV_TEST_DB")
            ?? "Host=localhost;Port=5433;Database=ticketing_inv_test;Username=postgres;Password=postgres")
        {
            ApplicationName = _applicationName,
            Database = _databaseName,
            Pooling = false,
            MaxPoolSize = 20,
            ConnectionIdleLifetime = 60
        };
        _connectionString = builder.ConnectionString;
        builder.Database = "postgres";
        _adminConnectionString = builder.ConnectionString;
    }

    public async Task InitializeAsync()
    {
        // Other inventory fixtures recreate their database. LISTEN sessions need
        // their own database so concurrent fixture resets cannot disconnect them.
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_databaseName}\"", connection);
        await create.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (_listenerB is not null)
        {
            await _listenerB.StopAsync(CancellationToken.None);
            _listenerB.Dispose();
        }
        _listenerB_Cts?.Cancel();
        _listenerB_Cts?.Dispose();
        _listenerB = null;

        if (_listener is not null)
        {
            await _listener.StopAsync(CancellationToken.None);
            _listener.Dispose();
        }
        _listenerCts?.Cancel();
        _listenerCts?.Dispose();
        _listener = null;

        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    private InventoryDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(_connectionString).Options);

    [Fact]
    public async Task Notify_AfterCommit_PublisherReceives()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var showId = Guid.NewGuid();

        await StartListenerAsync(publisher);

        var payload = new AvailabilityChangedPayload(
            showId, "Bucket", Guid.NewGuid(), "Held", 99, 123456789);

        // Notify trong transaction rồi COMMIT → publisher nhận
        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.CommitAsync();
        }

        var published = await publisher.WaitForAsync(
            changes => changes.Any(c => c.TargetId == payload.TargetId),
            TimeSpan.FromSeconds(10));
        var received = published.Single(c => c.TargetId == payload.TargetId);
        Assert.Equal(payload.AvailableCount, received.AvailableCount);
        Assert.Equal(payload.ShowId, received.ShowId);
    }

    [Fact]
    public async Task Notify_ThenRollback_PublisherDoesNotReceive()
    {
        var publisher = new RecordingAvailabilityPublisher();
        await StartListenerAsync(publisher);

        var payload = new AvailabilityChangedPayload(
            Guid.NewGuid(), "Seat", Guid.NewGuid(), "Held", null, 1);

        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.RollbackAsync();
        }

        // Notify trong transaction rồi ROLLBACK → NOTIFY không deliver → KHÔNG publish
        // thay đổi này cho bất kỳ ai.
        //
        // Lưu ý: các listener của test khác trong suite cùng LISTEN channel này
        // (Postgres fan-out tới mọi session đang LISTEN), nên assert theo PAYLOAD RIÊNG
        // của test thay vì assert publisher rỗng tuyệt đối — giống hành vi lọc theo
        // ShowId của broadcaster cũ.
        await Task.Delay(2000);
        Assert.DoesNotContain(publisher.Snapshot, c => c.TargetId == payload.TargetId);
    }

    [Fact]
    public async Task Chunk_SeatsExceedingNotifyLimit_StillAllDelivered()
    {
        var publisher = new RecordingAvailabilityPublisher();
        var showId = Guid.NewGuid();

        await StartListenerAsync(publisher);

        // 500 seats → payload JSON vượt 8000B NOTIFY → notifier phải chunk thành nhiều NOTIFY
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

        var published = await publisher.WaitForAsync(
            list => list.Count >= 500, TimeSpan.FromSeconds(15));

        Assert.Equal(500, published.Count);
        Assert.Equal(500, published.Select(c => c.TargetId).Distinct().Count());
    }

    [Fact]
    public async Task CrossInstance_NotifyFromInstanceA_InstanceBPublisherReceives()
    {
        // Giả lập 2 instance API độc lập (đề án §3/§10): mỗi instance có listener + publisher
        // riêng, KHÔNG share state, chỉ nối với nhau qua Postgres LISTEN/NOTIFY.
        var publisherA = new RecordingAvailabilityPublisher();
        var publisherB = new RecordingAvailabilityPublisher();
        var showId = Guid.NewGuid();

        await StartListenerAsync(publisherA);
        await StartListenerBAsync(publisherB);

        var payload = new AvailabilityChangedPayload(
            showId, "Seat", Guid.NewGuid(), "Held", null, 7);

        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.CommitAsync();
        }

        // Instance B phải nhận được update dù giao dịch xảy ra ở A (qua Postgres,
        // không in-process) — mỗi instance tự gửi cho SignalR connections của mình.
        var publishedOnB = await publisherB.WaitForAsync(
            changes => changes.Any(c => c.TargetId == payload.TargetId),
            TimeSpan.FromSeconds(10));
        Assert.Equal(payload.Version, publishedOnB.Single(c => c.TargetId == payload.TargetId).Version);
    }

    [Fact]
    public async Task CrossInstance_RollbackOnA_NoDeliveryToB()
    {
        var publisherA = new RecordingAvailabilityPublisher();
        var publisherB = new RecordingAvailabilityPublisher();

        await StartListenerAsync(publisherA);
        await StartListenerBAsync(publisherB);

        var payload = new AvailabilityChangedPayload(
            Guid.NewGuid(), "Seat", Guid.NewGuid(), "Held", null, 8);

        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var notifier = new AvailabilityNotifier(db);
            await notifier.NotifyAsync([payload], CancellationToken.None);
            await tx.RollbackAsync();
        }

        // Rollback ở A → không instance nào được publish thay đổi này.
        // Assert theo TargetId riêng của test (channel NOTIFY được nhiều listener chia sẻ).
        await Task.Delay(2000);
        Assert.DoesNotContain(publisherA.Snapshot, c => c.TargetId == payload.TargetId);
        Assert.DoesNotContain(publisherB.Snapshot, c => c.TargetId == payload.TargetId);
    }

    private InventoryNotifyListener CreateListener(RecordingAvailabilityPublisher publisher)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = _connectionString
            })
            .Build();

        return new InventoryNotifyListener(
            config, publisher, NullLogger<InventoryNotifyListener>.Instance);
    }

    private async Task StartListenerAsync(RecordingAvailabilityPublisher publisher)
    {
        if (_listener is not null)
            return;

        _listener = CreateListener(publisher);
        _listenerCts = new CancellationTokenSource();
        await _listener.StartAsync(_listenerCts.Token);
        await WaitForListenerCountAsync(1, TimeSpan.FromSeconds(10));
    }

    private async Task StartListenerBAsync(RecordingAvailabilityPublisher publisher)
    {
        _listenerB = CreateListener(publisher);
        _listenerB_Cts = new CancellationTokenSource();
        await _listenerB.StartAsync(_listenerB_Cts.Token);
        await WaitForListenerCountAsync(2, TimeSpan.FromSeconds(10));
    }

    private async Task WaitForListenerCountAsync(int expected, TimeSpan timeout)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM pg_stat_activity " +
            "WHERE application_name = @applicationName AND datname = current_database() " +
            "AND state = 'idle' AND query = 'LISTEN inventory_availability'",
            connection);
        command.Parameters.AddWithValue("applicationName", _applicationName);

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var count = Convert.ToInt32(await command.ExecuteScalarAsync());
            if (count >= expected)
                return;

            await Task.Delay(25);
        }

        throw new TimeoutException(
            $"Expected {expected} PostgreSQL availability listener(s) to be ready, but they did not start in time.");
    }
}
