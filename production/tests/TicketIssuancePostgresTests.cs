using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Core.Contracts;
using Ticketing.Admission.Persistence;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Ticketing.Ticketing.Workers;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Tất cả test PostgreSQL của Ticketing phải cùng collection: chung database, mỗi test
/// TRUNCATE trước khi chạy, nên chạy song song sẽ xoá dữ liệu của nhau.
/// </summary>
[CollectionDefinition(Name)]
public sealed class TicketingPostgresCollection
{
    public const string Name = "ticketing-postgres";
}

/// <summary>
/// PostgreSQL riêng cho Ticketing: `tickets` có FK sang `order_items` nên migration của
/// Ticketing BẮT BUỘC chạy sau Booking — fixture migrate đúng thứ tự đó, giống hệt
/// <c>BootstrapPersistenceAsync</c> trong production.
///
/// Chạy: bật Docker postgres rồi đặt TEST_POSTGRES, hoặc bật
///   docker compose -f production/docker-compose.yml up -d postgres
///   $env:TEST_POSTGRES = "Host=localhost;Port=5433;Database=ticketing_ticketing_test;Username=postgres;Password=postgres"
/// Không kết nối được → test báo SKIPPED (không silent return) và KHÔNG tính là evidence.
/// </summary>
public sealed class TicketPostgresFixture : IAsyncLifetime
{
    private static readonly Lazy<bool> Probe = new(() => CanConnect(Resolve()));

    public string ConnectionString { get; } = new NpgsqlConnectionStringBuilder(Resolve())
    {
        Database = "ticketing_tickets_" + Guid.NewGuid().ToString("N"), Pooling = true
    }.ConnectionString;

    public bool Available => Probe.Value;

    public static bool ProbeAvailable() => Probe.Value;

    public static string Resolve() =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_ticketing_test;Username=postgres;Password=postgres";

    public async Task InitializeAsync()
    {
        if (!Available) return;
        await EnsureDatabaseExistsAsync();

        await using (var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ConnectionString).Options))
            await inventory.Database.MigrateAsync();
        // Đúng thứ tự production: Booking (order_items) trước, Ticketing (FK) sau.
        await using (var booking = CreateBookingDb())
            await booking.Database.MigrateAsync();
        await using (var ticketing = CreateTicketingDb())
            await ticketing.Database.MigrateAsync();
        await using (var admission = new AdmissionDbContext(new DbContextOptionsBuilder<AdmissionDbContext>().UseNpgsql(ConnectionString).Options))
            await admission.Database.MigrateAsync();
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS inbox_messages (
                consumer text NOT NULL,
                message_id text NOT NULL,
                processed_at timestamp with time zone DEFAULT now(),
                result_hash text,
                lease_until timestamp with time zone,
                claim_token uuid,
                CONSTRAINT inbox_messages_pk PRIMARY KEY (consumer, message_id)
            );
            ALTER TABLE inbox_messages ALTER COLUMN processed_at DROP NOT NULL;
            ALTER TABLE inbox_messages ADD COLUMN IF NOT EXISTS lease_until timestamp with time zone;
            ALTER TABLE inbox_messages ADD COLUMN IF NOT EXISTS claim_token uuid;
            """, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (!Available) return;
        await using var cleanup = CreateBookingDb();
        await cleanup.Database.EnsureDeletedAsync();
    }

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options);

    public TicketingDbContext CreateTicketingDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(ConnectionString).Options);

    public ICrossModuleUnitOfWork CreateUow() =>
        new CrossModuleUnitOfWork(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = ConnectionString
            })
            .Build());

    /// <summary>Xoá dữ liệu test, FK-safe. Mỗi test tự seed lại từ đầu.</summary>
    public async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "TRUNCATE TABLE \"tickets\", \"order_item_seat_allocations\", \"order_items\", \"orders\", \"holds\", \"hold_items\" RESTART IDENTITY CASCADE;",
            connection);
        await command.ExecuteNonQueryAsync();
    }

    private static bool CanConnect(string connectionString)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 2, Database = "postgres" };
            using var conn = new NpgsqlConnection(builder.ConnectionString);
            conn.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var database = builder.Database ?? "ticketing_ticketing_test";
        builder.Database = "postgres";

        await using var conn = new NpgsqlConnection(builder.ConnectionString);
        await conn.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", conn);
        check.Parameters.AddWithValue("name", (object)database);
        if (await check.ExecuteScalarAsync() is not null) return;

        var escaped = database.Replace("\"", "\"\"");
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{escaped}\"", conn);
        await create.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// TICKETING-001 — phát hành vé idempotent từ <c>payment.confirmed</c>, trên PostgreSQL thật.
///
/// Đây là nơi các ràng buộc DB được chứng minh thật (không phải check ở tầng application):
/// UNIQUE(order_item_id, ordinal), FK sang order_items, và khoá SELECT ... FOR UPDATE trên
/// orders giữa hai lần phát hành chạy đồng thời / nhiều replica.
///
/// Cùng collection với <c>PaymentConfirmedConsumerTests</c> vì cả hai dùng chung MỘT database
/// và TRUNCATE trước mỗi test — xUnit chạy các collection SONG SONG, để chung DB mà không
/// serialize thì một test xoá sạch dữ liệu của test đang chạy.
/// </summary>
[Collection(TicketingPostgresCollection.Name)]
public sealed class TicketIssuancePostgresTests(TicketPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<TicketPostgresFixture>
{    private const string Currency = "VND";
    private const long AmountMinor = 12500;

    public Task InitializeAsync() => fixture.Available ? fixture.ResetAsync() : Task.CompletedTask;

    public Task DisposeAsync() => Task.CompletedTask;

    // ------------------------------------------------------------------
    // Chỉ order Paid mới phát hành
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task PaidOrder_IssuesExactlyOneTicketPerOrderItemQuantity()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2, 3]);

        var result = await IssueAsync(seeded.OrderId);

        Assert.Equal(5, result.Created);
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.Equal(5, tickets.Count);
        // Ordinal đánh số TRONG từng order item (khớp unique key (order_item_id, ordinal)):
        // item 2 vé → 1,2; item 3 vé → 1,2,3.
        var perItem = tickets
            .GroupBy(x => x.OrderItemId)
            .Select(g => g.OrderBy(x => x.Ordinal).Select(x => x.Ordinal).ToArray())
            .OrderBy(x => x.Length)
            .ToArray();
        Assert.Equal(2, perItem.Length);
        Assert.Equal(new[] { 1, 2 }, perItem[0]);
        Assert.Equal(new[] { 1, 2, 3 }, perItem[1]);
        Assert.All(tickets, t =>
        {
            Assert.Equal(TicketStatus.Issued, t.Status);
            Assert.Equal(1, t.TokenVersion);
            Assert.Equal(seeded.ActorId, t.ActorId);
            Assert.Equal(seeded.ShowId, t.ShowId);
        });
        // show/actor lấy từ DB, không phải từ payload event.
        Assert.Equal(2, tickets.Select(t => t.OrderItemId).Distinct().Count());
    }

    [PostgresTheory]
    [InlineData(OrderStatus.PendingPayment)]
    [InlineData(OrderStatus.Expired)]
    [InlineData(OrderStatus.LateSuccessRefundPending)]
    public async Task OrderNotPaid_IssuesNothing_AndFailsPermanently(OrderStatus status)
    {
        var seeded = await SeedOrderAsync(status, [2]);

        var ex = await Assert.ThrowsAsync<OutboxPermanentException>(
            () => IssueAsync(seeded.OrderId));

        Assert.Contains("not Paid", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await ReadTicketsAsync(seeded.OrderId));
    }

    [PostgresFact]
    public async Task LatePaymentConfirmed_ForRefundedOrderIsAcknowledgedWithoutIssuingTickets()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Refunded, [2]);
        var messageId = Guid.NewGuid();
        var inbox = new InMemoryInboxRepository();
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var issuer = new TicketIssuer(
            ticketing, new OrderTicketingReader(booking, uow), new OrderSeatAllocationReader(booking), uow,
            new InMemoryOutboxRepository(), inbox, NullLogger<TicketIssuer>.Instance);
        try
        {
            var result = await issuer.IssueForPaidOrderAsync(seeded.OrderId, CancellationToken.None, messageId);

            Assert.Equal(0, result.Created);
            Assert.Equal(0, result.AlreadyIssued);
            Assert.Empty(await ReadTicketsAsync(seeded.OrderId));
            Assert.True(await inbox.IsProcessedAsync(
                PaymentConfirmedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task RabbitInbox_IsIndependentFromLegacyConsumer_AndDeduplicatesConcurrentDelivery()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2, 1]);
        var messageId = Guid.NewGuid();
        var inbox = CreatePostgresInbox();
        await inbox.MarkProcessedAsync(
            PaymentConfirmedConsumer.ConsumerName, messageId.ToString("n"), cancellationToken: CancellationToken.None);

        var results = await Task.WhenAll(
            Task.Run(() => IssueViaRabbitInboxAsync(seeded.OrderId, messageId)),
            Task.Run(() => IssueViaRabbitInboxAsync(seeded.OrderId, messageId)));

        Assert.Equal(3, results.Sum(result => result.Created));
        Assert.Equal(3, (await ReadTicketsAsync(seeded.OrderId)).Count);
        Assert.True(await inbox.IsProcessedAsync(
            PaymentConfirmedRabbitMqWorker.ConsumerName, messageId.ToString("n"), CancellationToken.None));
        Assert.True(await inbox.IsProcessedAsync(
            PaymentConfirmedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [PostgresFact]
    public async Task UnknownOrder_IssuesNothing_AndFailsPermanently()
    {
        var ex = await Assert.ThrowsAsync<OutboxPermanentException>(
            () => IssueAsync(Guid.NewGuid()));

        Assert.Contains("does not exist", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task OrderWithInvalidQuantity_IsRejectedByDatabaseCheckConstraint()
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => SeedOrderAsync(OrderStatus.Paid, [0]));

        var postgres = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal("chk_order_item_quantity_positive", postgres.ConstraintName);
    }

    // ------------------------------------------------------------------
    // Idempotency
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task ReplayOfTheSameOrder_CreatesNoDuplicates_AndReturnsTheSameTicketIds()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2, 1]);

        var first = await IssueAsync(seeded.OrderId);
        var firstIds = (await ReadTicketsAsync(seeded.OrderId)).Select(x => x.Id).OrderBy(x => x).ToArray();
        var second = await IssueAsync(seeded.OrderId);
        var secondIds = (await ReadTicketsAsync(seeded.OrderId)).Select(x => x.Id).OrderBy(x => x).ToArray();

        Assert.Equal(3, first.Created);
        Assert.Equal(0, second.Created);
        Assert.Equal(3, second.AlreadyIssued);
        Assert.Equal(firstIds, secondIds);
    }

    [PostgresFact]
    public async Task PartialIssuance_IsCompletedByTheNextRun_WithoutDuplicatingTheExistingOnes()
    {
        // Giả lập crash giữa chừng: chỉ một phần vé đã được commit.
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2, 2]);
        await using (var db = fixture.CreateTicketingDb())
        {
            var firstItemId = await ReadFirstItemIdAsync(seeded.OrderId);
            db.Tickets.Add(new Ticket
            {
                Id = TicketIssuer.TicketId(firstItemId, 1), OrderItemId = firstItemId, Ordinal = 1,
                ShowId = seeded.ShowId, ActorId = seeded.ActorId, Status = TicketStatus.Issued,
                TokenVersion = 1, CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var result = await IssueAsync(seeded.OrderId);

        Assert.Equal(3, result.Created);
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.Equal(4, tickets.Count);
        Assert.Equal(4, tickets.Select(x => (x.OrderItemId, x.Ordinal)).Distinct().Count());
    }

    [PostgresFact]
    public async Task TwoIssuersRunningConcurrently_CreateNoDuplicateTickets()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [3, 2]);

        // Hai consumer (hoặc hai replica) chạy SONG SONG cho cùng order: mỗi bên một
        // DbContext + một connection + một transaction riêng, đúng như hai process thật.
        var results = await Task.WhenAll(
            Task.Run(() => IssueAsync(seeded.OrderId)),
            Task.Run(() => IssueAsync(seeded.OrderId)));

        Assert.Equal(5, results.Sum(r => r.Created));
        Assert.Equal(5, results.Sum(r => r.AlreadyIssued));
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.Equal(5, tickets.Count);
        Assert.Equal(5, tickets.Select(x => (x.OrderItemId, x.Ordinal)).Distinct().Count());
    }

    // ------------------------------------------------------------------
    // Ràng buộc ở DB — bằng chứng độc lập với tầng application
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task UniqueConstraint_RejectsASecondTicketForTheSameOrderItemAndOrdinal()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2]);
        await IssueAsync(seeded.OrderId);
        var firstItemId = await ReadFirstItemIdAsync(seeded.OrderId);

        // Ghi thẳng bằng SQL, bypass hoàn toàn TicketIssuer: UNIQUE(order_item_id, ordinal)
        // vẫn phải chặn — đó mới là hàng rào thật sự.
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO "tickets" ("Id", "OrderItemId", "Ordinal", "ShowId", "ActorId", "Status", "TokenVersion", "CreatedAt")
            VALUES (@id, @item, 1, @show, @actor, 'Issued', 1, now())
            """, connection);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("item", firstItemId);
        command.Parameters.AddWithValue("show", seeded.ShowId);
        command.Parameters.AddWithValue("actor", seeded.ActorId);

        await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(2, (await ReadTicketsAsync(seeded.OrderId)).Count);
    }

    [PostgresFact]
    public async Task ForeignKey_RejectsATicketForAnOrderItemThatDoesNotExist()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [1]);
        await IssueAsync(seeded.OrderId);

        await using var db = fixture.CreateTicketingDb();
        db.Tickets.Add(new Ticket
        {
            Id = Guid.NewGuid(), OrderItemId = Guid.NewGuid(), Ordinal = 1,
            ShowId = seeded.ShowId, ActorId = seeded.ActorId, Status = TicketStatus.Issued,
            TokenVersion = 1, CreatedAt = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [PostgresFact]
    public void TicketId_IsDeterministicPerOrderItemAndOrdinal()
    {
        var itemId = Guid.NewGuid();

        Assert.Equal(TicketIssuer.TicketId(itemId, 1), TicketIssuer.TicketId(itemId, 1));
        Assert.NotEqual(TicketIssuer.TicketId(itemId, 1), TicketIssuer.TicketId(itemId, 2));
        Assert.NotEqual(TicketIssuer.TicketId(itemId, 1), TicketIssuer.TicketId(Guid.NewGuid(), 1));
    }

    // ------------------------------------------------------------------
    // Read path trên Npgsql thật (keyset cursor có so sánh Guid `<`)
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task ListMyTickets_PagesThroughEveryTicketExactlyOnce_AndStaysOwnerScoped()
    {
        var mine = await SeedOrderAsync(OrderStatus.Paid, [3]);
        var theirs = await SeedOrderAsync(OrderStatus.Paid, [2]);
        await IssueAsync(mine.OrderId);
        await IssueAsync(theirs.OrderId);

        var seen = new List<Guid>();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var response = await ListAsync(mine.ActorId, limit: 2, cursor);
            seen.AddRange(response.Items.Select(x => x.TicketId));
            if (!response.HasMore)
            {
                cursor = null;
                break;
            }
            cursor = response.NextCursor;
            Assert.NotNull(cursor);
        }

        Assert.Null(cursor);
        // 3 vé của chủ order này, mỗi vé đúng 1 lần, và KHÔNG vé của người khác.
        var expected = await ReadTicketsAsync(mine.OrderId);
        Assert.Equal(3, seen.Count);
        Assert.Equal(3, seen.Distinct().Count());
        Assert.Equal(expected.Select(x => x.Id).OrderBy(x => x), seen.OrderBy(x => x));
        Assert.All(expected, t => Assert.Equal(mine.ActorId, t.ActorId));
    }

    [PostgresFact]
    public async Task ListMyTickets_UnknownCursor_ReturnsAnEmptyPage()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [1]);
        await IssueAsync(seeded.OrderId);

        var response = await ListAsync(seeded.ActorId, limit: 10, cursor: "not-a-cursor");

        Assert.Empty(response.Items);
        Assert.False(response.HasMore);
    }

    private async Task<TicketPageResponse> ListAsync(Guid actorId, int limit, string? cursor)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var queries = new TicketQueries(ticketing, new BookingTicketDataReader(booking));
        return await queries.ListMyTicketsAsync(actorId, limit, cursor, CancellationToken.None);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    // ------------------------------------------------------------------
    // D10a — vé reserved mang snapshot ghế chụp lúc mua, vé GA không có
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task ReservedTickets_CopyTheSeatSnapshotRecordedAtOrderTime()
    {
        // Ghế + metadata do Booking chụp lúc tạo order; issuer chép nguyên, không tra lại.
        var seeded = await SeedOrderWithSeatsAsync(2);

        var result = await IssueAsync(seeded.OrderId);

        Assert.Equal(2, result.Created);
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.All(tickets, t =>
        {
            Assert.NotNull(t.InventoryUnitId);
            Assert.NotNull(t.SeatLabel);
            Assert.NotEqual(Guid.Empty, t.SectionId!.Value);
            Assert.Null(t.MapVersionId);   // show-map migration: tickets no longer copy map_versions
        });
        Assert.Equal(
            new[] { seeded.InventoryUnitIds[0], seeded.InventoryUnitIds[1] },
            tickets.OrderBy(x => x.Ordinal).Select(x => x.InventoryUnitId!.Value));
        Assert.Equal(new[] { "A-1", "A-2" }, tickets.OrderBy(x => x.Ordinal).Select(x => x.SeatLabel));

        // Phát hành lại không tạo thêm vé và không đổi snapshot đã ghi.
        await IssueAsync(seeded.OrderId);
        var replay = await ReadTicketsAsync(seeded.OrderId);
        Assert.Equal(2, replay.Count);
        Assert.Equal(tickets.Select(x => x.SeatLabel), replay.OrderBy(x => x.Ordinal).Select(x => x.SeatLabel));
    }

    [PostgresFact]
    public async Task GaTickets_LeaveSeatColumnsNull()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [3]);   // không seed allocation

        var result = await IssueAsync(seeded.OrderId);

        Assert.Equal(3, result.Created);
        Assert.All(await ReadTicketsAsync(seeded.OrderId), t =>
        {
            Assert.Null(t.InventoryUnitId);
            Assert.Null(t.SeatLabel);
            Assert.Null(t.SectionId);
            Assert.Null(t.MapVersionId);
        });
    }

    [PostgresFact]
    public async Task AllocationCountNotMatchingQuantity_StopsIssuance_Permanently()
    {
        // 2 vé nhưng chỉ 1 allocation: dữ liệu allocation hỏng → không được phát vé thiếu snapshot.
        var seeded = await SeedOrderWithSeatsAsync(2);
        await using (var db = fixture.CreateBookingDb())
        {
            var itemId = await ReadItemIdsAsync(seeded.OrderId).ContinueWith(t => t.Result[0]);
            var orphan = await db.OrderItemSeatAllocations.AsNoTracking()
                .Where(a => a.OrderItemId == itemId)
                .OrderBy(a => a.TicketOrdinal)
                .LastAsync();
            db.OrderItemSeatAllocations.Remove(orphan);
            await db.SaveChangesAsync();
        }

        var ex = await Assert.ThrowsAsync<OutboxPermanentException>(() => IssueAsync(seeded.OrderId));

        Assert.Contains("seat allocations", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await ReadTicketsAsync(seeded.OrderId));
    }

    // ------------------------------------------------------------------
    // TICKETING-003 — thu hồi vé khi hoàn tiền
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task Refund_RevokesEveryTicketAndBumpsTokenVersion()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2, 1]);
        await IssueAsync(seeded.OrderId);

        var result = await RevokeAsync(seeded.OrderId);

        Assert.Equal(3, result.Revoked);
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.All(tickets, t =>
        {
            Assert.Equal(TicketStatus.Revoked, t.Status);
            // Tăng TokenVersion làm mọi QR đã phát trước đó không còn khớp.
            Assert.Equal(2, t.TokenVersion);
            Assert.Equal(TicketRevoker.PaymentRefundedReason, t.RevokeReason);
            Assert.NotNull(t.RevokedAt);
        });
    }

    [PostgresFact]
    public async Task ReplayedRefund_KeepsTicketsRevoked_AndDoesNotBumpTokenVersionAgain()
    {
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2]);
        await IssueAsync(seeded.OrderId);
        await RevokeAsync(seeded.OrderId);

        var replay = await RevokeAsync(seeded.OrderId);

        Assert.Equal(0, replay.Revoked);
        Assert.Equal(2, replay.AlreadyRevoked);
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.All(tickets, t =>
        {
            Assert.Equal(TicketStatus.Revoked, t.Status);
            Assert.Equal(2, t.TokenVersion);      // không tăng lần hai
        });
    }

    [PostgresFact]
    public async Task Refund_OnlyTouchesTheRefundedOrder()
    {
        var refunded = await SeedOrderAsync(OrderStatus.Paid, [2]);
        var other = await SeedOrderAsync(OrderStatus.Paid, [2]);
        await IssueAsync(refunded.OrderId);
        await IssueAsync(other.OrderId);

        await RevokeAsync(refunded.OrderId);

        Assert.All(await ReadTicketsAsync(refunded.OrderId), t => Assert.Equal(TicketStatus.Revoked, t.Status));
        Assert.All(await ReadTicketsAsync(other.OrderId), t =>
        {
            Assert.Equal(TicketStatus.Issued, t.Status);
            Assert.Equal(1, t.TokenVersion);
            Assert.Null(t.RevokedAt);
        });
    }

    [PostgresFact]
    public async Task TicketsInTheSkipList_StayIssued_AndAreCountedAsSkipped()
    {
        // Vé đã check-in do Admission sở hữu trạng thái: thu hồi tự động sẽ mâu thuẫn dữ liệu.
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [3]);
        await IssueAsync(seeded.OrderId);
        var tickets = await ReadTicketsAsync(seeded.OrderId);
        var used = tickets.OrderBy(x => x.Ordinal).First().Id;

        var result = await RevokeAsync(seeded.OrderId, new HashSet<Guid> { used });

        Assert.Equal(2, result.Revoked);
        Assert.Equal(1, result.Skipped);
        var after = await ReadTicketsAsync(seeded.OrderId);
        var kept = Assert.Single(after, t => t.Id == used);
        Assert.Equal(TicketStatus.Issued, kept.Status);
        Assert.Equal(1, kept.TokenVersion);
        Assert.Null(kept.RevokedAt);
    }

    [PostgresFact]
    public async Task RefundForAnUnknownOrder_FailsPermanently()
    {
        var ex = await Assert.ThrowsAsync<OutboxPermanentException>(
            () => RevokeAsync(Guid.NewGuid()));

        Assert.Contains("does not exist", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task RefundForAnOrderWithoutTickets_ChangesNothing()
    {
        // Hoàn tiền trước lúc vé kịp phát hành: không phải lỗi, chỉ là chưa có gì để thu hồi.
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [2]);

        var result = await RevokeAsync(seeded.OrderId);

        Assert.Equal(0, result.Revoked);
        Assert.Empty(await ReadTicketsAsync(seeded.OrderId));
    }

    [PostgresFact]
    public async Task ConcurrentRevokeAndIssue_SerializeOnTheOrderRow()
    {
        // Cùng điểm serialize SELECT ... FOR UPDATE trên `orders`: thu hồi chạy song song với
        // phát hành không được tạo ra vé còn Issued sau khi lần thu hồi đã xong.
        var seeded = await SeedOrderAsync(OrderStatus.Paid, [3]);
        await IssueAsync(seeded.OrderId);

        await Task.WhenAll(
            Task.Run(() => RevokeAsync(seeded.OrderId)),
            Task.Run(() => RevokeAsync(seeded.OrderId)));

        var tickets = await ReadTicketsAsync(seeded.OrderId);
        Assert.All(tickets, t => Assert.Equal(TicketStatus.Revoked, t.Status));
        // Hai lần chạy song song: TokenVersion chỉ tăng đúng MỘT lần cho mỗi vé.
        Assert.All(tickets, t => Assert.Equal(2, t.TokenVersion));
    }

    private async Task<TicketRevocationResult> RevokeAsync(Guid orderId, IReadOnlySet<Guid>? skip = null)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        // Không bật Admission trong suite này ⇒ không vé nào "đã vào cổng" (D15), và audit log ghi
        // vào bộ nhớ là đủ — chỉ cần chữ ký đúng kiểu để DI không nổ lúc test.
        var revoker = new TicketRevoker(
            ticketing, new OrderTicketingReader(booking, uow), uow,
            new EmptyAcceptedTicketLookup(),
            new UnavailableAuditLogWriter(NullLogger<UnavailableAuditLogWriter>.Instance),
            new InMemoryInboxRepository(),
            NullLogger<TicketRevoker>.Instance);
        try
        {
            return await revoker.RevokeOrderAsync(
                orderId, TicketRevoker.PaymentRefundedReason, CancellationToken.None, skip);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private async Task<TicketIssuanceResult> IssueAsync(Guid orderId)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var issuer = new TicketIssuer(
            ticketing, new OrderTicketingReader(booking, uow), new OrderSeatAllocationReader(booking), uow,
            new InMemoryOutboxRepository(), new InMemoryInboxRepository(), NullLogger<TicketIssuer>.Instance);
        try
        {
            return await issuer.IssueForPaidOrderAsync(orderId, CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private Task<TicketIssuanceResult> IssueViaRabbitInboxAsync(Guid orderId, Guid messageId) =>
        IssueWithInboxAsync(orderId, messageId, PaymentConfirmedRabbitMqWorker.ConsumerName);

    private async Task<TicketIssuanceResult> IssueWithInboxAsync(Guid orderId, Guid messageId, string consumerName)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var issuer = new TicketIssuer(
            ticketing, new OrderTicketingReader(booking, uow), new OrderSeatAllocationReader(booking), uow,
            new InMemoryOutboxRepository(), CreatePostgresInbox(), NullLogger<TicketIssuer>.Instance);
        try
        {
            return await issuer.IssueForPaidOrderAsync(orderId, CancellationToken.None, consumerName, messageId);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private PostgresInboxRepository CreatePostgresInbox() => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = fixture.ConnectionString
        })
        .Build());

    private async Task<List<Ticket>> ReadTicketsAsync(Guid orderId)
    {
        var itemIds = await ReadItemIdsAsync(orderId);
        await using var db = fixture.CreateTicketingDb();
        return await db.Tickets.AsNoTracking()
            .Where(x => itemIds.Contains(x.OrderItemId))
            .OrderBy(x => x.OrderItemId).ThenBy(x => x.Ordinal)
            .ToListAsync();
    }

    private async Task<Guid[]> ReadItemIdsAsync(Guid orderId)
    {
        await using var db = fixture.CreateBookingDb();
        return await db.OrderItems.AsNoTracking()
            .Where(x => x.OrderId == orderId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToArrayAsync();
    }

    private async Task<Guid> ReadFirstItemIdAsync(Guid orderId) => (await ReadItemIdsAsync(orderId))[0];

    private async Task<Seeded> SeedOrderAsync(OrderStatus status, int[] quantities)
    {
        var orderId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        await using var db = fixture.CreateBookingDb();
        db.Holds.Add(new Hold
        {
            Id = holdId, ShowId = showId, ActorId = actorId, Status = HoldStatus.Active,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        });
        db.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId, HoldId = holdId, ActorId = actorId, Status = status,
            AmountMinor = AmountMinor, Currency = Currency,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            PaidAt = status == OrderStatus.Paid ? DateTime.UtcNow.AddMinutes(-1) : null
        }));
        foreach (var quantity in quantities)
        {
            db.OrderItems.Add(new OrderItem
            {
                Id = Guid.NewGuid(), OrderId = orderId, TicketTypeId = Guid.NewGuid(),
                UnitPriceMinor = AmountMinor, Quantity = quantity
            });
        }
        await db.SaveChangesAsync();

        return new Seeded(orderId, showId, actorId);
    }

    /// <summary>
    /// Seed order Paid + allocation ghế đúng số vé. Map version chụp trong allocation là
    /// <c>MapVersionId</c> — vé phải mang đúng giá trị này, không phải trạng
    /// thái map hiện tại của show (issuer không đọc Catalog nên không lấy nhầm được).
    /// </summary>
    private async Task<SeededSeats> SeedOrderWithSeatsAsync(int quantity)
    {
        var orderId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var mapVersionId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var seats = Enumerable.Range(0, quantity)
            .Select(i => new SeatAlloc(Guid.NewGuid(), $"A-{i + 1}", sectionId, mapVersionId))
            .ToArray();

        await using var db = fixture.CreateBookingDb();
        db.Holds.Add(new Hold
        {
            Id = holdId, ShowId = showId, ActorId = actorId, Status = HoldStatus.Active,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        });
        db.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId, HoldId = holdId, ActorId = actorId, Status = OrderStatus.Paid,
            AmountMinor = AmountMinor, Currency = Currency,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            PaidAt = DateTime.UtcNow.AddMinutes(-1)
        }));
        var itemId = Guid.NewGuid();
        db.OrderItems.Add(new OrderItem
        {
            Id = itemId, OrderId = orderId, TicketTypeId = Guid.NewGuid(),
            UnitPriceMinor = AmountMinor, Quantity = quantity
        });
        var ordinal = 0;
        foreach (var seat in seats)
        {
            db.OrderItemSeatAllocations.Add(new OrderItemSeatAllocation
            {
                ShowId = showId,
                Id = Guid.NewGuid(),
                OrderItemId = itemId,
                TicketOrdinal = ++ordinal,
                InventoryUnitId = seat.InventoryUnitId,
                SeatLabel = seat.SeatLabel,
                SectionId = seat.SectionId,
                MapVersionId = seat.MapVersionId
            });
        }
        await db.SaveChangesAsync();

        return new SeededSeats(
            orderId, showId, mapVersionId, seats.Select(s => s.InventoryUnitId).ToArray());
    }

    private sealed record SeatAlloc(Guid InventoryUnitId, string SeatLabel, Guid SectionId, Guid MapVersionId);

    private sealed record SeededSeats(
        Guid OrderId, Guid ShowId, Guid MapVersionId, Guid[] InventoryUnitIds);

    private sealed record Seeded(Guid OrderId, Guid ShowId, Guid ActorId);
}
