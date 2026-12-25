using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;
using Ticketing.Admission.Application;
using Ticketing.Admission.Application.Qr;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Application.Queries;
using Ticketing.Core.Contracts;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Booking.Infrastructure.Workers;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Payment.Application;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Invariant tài chính THẬT của <see cref="PaymentSettlementService"/> trên PostgreSQL
/// (row lock + provider event unique + outbox) và các ràng buộc DB mà webhook/refund dựa vào.
///
/// Chạy: đặt TEST_POSTGRES (hoặc TICKETING_TEST_DB) = chuỗi kết nối PostgreSQL, hoặc bật Docker:
///   docker compose -f production/docker-compose.yml up -d postgres
///   $env:TEST_POSTGRES = "Host=localhost;Port=5433;Database=ticketing_payment_test;Username=postgres;Password=postgres"
///   dotnet test production/tests/Ticketing.Api.Tests.csproj --filter "FullyQualifiedName~PaymentSettlementPostgres"
/// Không kết nối được → test báo SKIPPED (không silent return), và TUYỆT ĐỐI không tính là evidence.
/// DB test phải là DB riêng; nếu đã có schema cũ thì drop trước khi chạy lại.
///
/// <c>VerifiedSuccess_WithoutProviderMoney_DoesNotSettle</c> và
/// <c>VerifiedSuccess_OnUnknownAttemptStillPayable_SettlesPaidOnce</c> là SPEC cho fix đang chờ:
/// đỏ trước khi fix land là ĐÚNG kỳ vọng (không được gate bằng env flag).
///
/// Inventory dùng double (MarkSold thật có test riêng ở module Inventory); outbox dùng double
/// ghi nhận để khỏi lặp DDL outbox_messages — tính transaction của outbox thuộc NEN_TANG-006.
/// Nếu <c>ApplyVerifiedRefundAsync</c> nhận thêm money: chỉ sửa helper <c>ApplyRefundAsync</c>.
/// </summary>
public sealed class PaymentPostgresFixture : IAsyncLifetime
{
    private static readonly Lazy<bool> Probe = new(() => CanConnect(Resolve()));

    public string ConnectionString { get; } = new NpgsqlConnectionStringBuilder(Resolve())
    {
        Database = "ticketing_payments_" + Guid.NewGuid().ToString("N"), Pooling = true
    }.ConnectionString;

    public bool Available => Probe.Value;

    public static bool ProbeAvailable() => Probe.Value;

    public static string Resolve() =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_payment_test;Username=postgres;Password=postgres";

    public async Task InitializeAsync()
    {
        if (!Available) return;

        await EnsureDatabaseExistsAsync();

        // Exercise real migrations rather than bypassing schema evolution with EnsureCreated.
        await using (var payment = CreatePaymentDb())
            await payment.Database.MigrateAsync();

        await using (var inventory = CreateInventoryDb())
            await inventory.Database.MigrateAsync();
        await using (var booking = CreateBookingDb())
            await booking.Database.MigrateAsync();
        await using (var ticketing = CreateTicketingDb())
            await ticketing.Database.MigrateAsync();
        await using (var admission = CreateAdmissionDb())
            await admission.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (!Available) return;
        await using var cleanup = CreateBookingDb();
        await cleanup.Database.EnsureDeletedAsync();
    }

    /// <summary>Probe discovery-time cho <see cref="PostgresFactAttribute"/> — timeout ngắn, cache 1 lần.</summary>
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

    public PaymentDbContext CreatePaymentDb() =>
        new(new DbContextOptionsBuilder<PaymentDbContext>().UseNpgsql(ConnectionString).Options);

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options);

    public InventoryDbContext CreateInventoryDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(ConnectionString).Options);

    public TicketingDbContext CreateTicketingDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(ConnectionString).Options);

    public AdmissionDbContext CreateAdmissionDb() =>
        new(new DbContextOptionsBuilder<AdmissionDbContext>().UseNpgsql(ConnectionString).Options);

    public ICrossModuleUnitOfWork CreateUow() =>
        new CrossModuleUnitOfWork(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = ConnectionString
            })
            .Build());

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var database = builder.Database ?? "ticketing_payment_test";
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
/// <see cref="FactAttribute"/> cho test cần PostgreSQL thật: probe lúc discovery, không kết nối
/// được thì runner báo <c>Skipped</c> ở máy dev. Job CI đặt REQUIRE_TEST_POSTGRES=true để thiếu
/// DB trở thành lỗi discovery thay vì một lần skip xanh.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (!PaymentPostgresFixture.ProbeAvailable())
        {
            if (string.Equals(Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES"), "true", StringComparison.OrdinalIgnoreCase)
                || Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES") == "1")
            {
                throw new InvalidOperationException(
                    "PostgreSQL-backed tests are required in this job, but TEST_POSTGRES/TICKETING_TEST_DB is unavailable.");
            }

            Skip = "SKIPPED: PostgreSQL không khả dụng — set TEST_POSTGRES/TICKETING_TEST_DB hoặc bật Docker "
                + "để chạy các integration tests cần PostgreSQL thật (không tính là evidence khi skip).";
        }
    }
}

public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (!PaymentPostgresFixture.ProbeAvailable())
        {
            if (string.Equals(Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES"), "true", StringComparison.OrdinalIgnoreCase)
                || Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES") == "1")
            {
                throw new InvalidOperationException(
                    "PostgreSQL-backed tests are required in this job, but TEST_POSTGRES/TICKETING_TEST_DB is unavailable.");
            }

            Skip = "SKIPPED: PostgreSQL không khả dụng — set TEST_POSTGRES/TICKETING_TEST_DB hoặc bật Docker "
                + "để chạy các integration tests cần PostgreSQL thật (không tính là evidence khi skip).";
        }
    }
}

/// <summary>
/// Dùng CHUNG collection với các suite PostgreSQL khác của assembly (TicketingPostgres).
///
/// <para>Lý do: khi <c>TEST_POSTGRES</c> trỏ cùng một database, mọi suite đều TRUNCATE các bảng
/// của mình trước mỗi test. Ở collection khác nhau xUnit chạy SONG SONG, nên suite payment bị
/// suite ticketing xoá dữ liệu giữa chừng ("Sequence contains no elements") và ngược lại. Xếp
/// chung một collection là để chúng chạy tuần tự — rẻ hơn nhiều so với dựng database riêng cho
/// từng suite, và vẫn giữ được tính chất TRUNCATE trước mỗi test.</para>
/// </summary>
[Collection(TicketingPostgresCollection.Name)]
public sealed class PaymentSettlementPostgresTests(PaymentPostgresFixture fixture)
    : IClassFixture<PaymentPostgresFixture>
{
    private const string Currency = "VND";
    private const long AmountMinor = 12500;
    /// <summary>Reference fixture seed sẵn trên exception; mọi call happy-path phải truyền đúng giá trị này.</summary>
    private const string RefundReference = "REF-FIXTURE-1";

    // ------------------------------------------------------------------
    // Verified payment success
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task VerifiedSuccess_SettlesPaidOnce_WithSingleConfirmedEvent()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var result = await SettleAsync(outbox, inventory, seeded, eventKey: $"paypal:{Guid.NewGuid():N}");

        Assert.Equal(PaymentSettlementOutcome.Settled, result.Outcome);
        Assert.Equal(1, inventory.MarkSoldCalls);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
        Assert.NotNull(state.Attempt.PaidAt);
        Assert.Equal(OrderStatus.Paid, state.Order.Status);
        Assert.Equal(HoldStatus.Converted, state.Hold.Status);
        Assert.Equal(1, outbox.CountOf("payment.confirmed", seeded.AttemptId));
    }

    [PostgresFact]
    public async Task VerifiedSuccess_DuplicateProviderEventKey_IsDuplicatedWithoutSecondOutbox()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();
        var eventKey = $"paypal:{Guid.NewGuid():N}";

        var results = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => SettleAsync(outbox, inventory, seeded, eventKey)));

        Assert.Single(results.Where(x => x.Outcome == PaymentSettlementOutcome.Settled));
        Assert.Equal(4, results.Count(x => x.Outcome is PaymentSettlementOutcome.Duplicate
            or PaymentSettlementOutcome.AlreadyResolved));

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
        Assert.Equal(1, outbox.CountOf("payment.confirmed", seeded.AttemptId)); // không double outbox
        Assert.Equal(1, inventory.MarkSoldCalls);
    }

    [PostgresFact]
    public async Task FiveDuplicateWebhooksAtHoldExpiry_CommitExactlyOneAllowedOutcome()
    {
        var seeded = await SeedAsync(
            attemptStatus: PaymentStatus.Pending,
            orderExpired: false,
            expiresIn: TimeSpan.FromMilliseconds(150));
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();
        var eventKey = $"paypal:{Guid.NewGuid():N}";

        await Task.Delay(125);
        var results = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => SettleAsync(outbox, inventory, seeded, eventKey)));

        var state = await ReadStateAsync(seeded);
        Assert.Contains(state.Order.Status, new[] { OrderStatus.Paid, OrderStatus.LateSuccessRefundPending });
        if (state.Order.Status == OrderStatus.Paid)
        {
            Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
            Assert.Equal(1, outbox.CountOf("payment.confirmed", seeded.AttemptId));
            Assert.Equal(0, outbox.CountOf("payment.late_success_refund_pending", seeded.AttemptId));
            Assert.Equal(1, inventory.MarkSoldCalls);
        }
        else
        {
            Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
            Assert.Equal(0, outbox.CountOf("payment.confirmed", seeded.AttemptId));
            Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", seeded.AttemptId));
            Assert.Equal(0, inventory.MarkSoldCalls);
        }

        Assert.Equal(1, outbox.Events.Count(x => x.AggregateId == seeded.AttemptId.ToString()));
        Assert.Equal(1, results.Count(x => x.StateChanged));
        Assert.Equal(4, results.Count(x => x.Outcome is PaymentSettlementOutcome.Duplicate
            or PaymentSettlementOutcome.AlreadyResolved));
    }

    [PostgresFact]
    public async Task SettlementAndHoldExpiryAtDeadline_KeepPaidInventoryConsistent()
    {
        const int orderCount = 40;
        var databaseNow = await ReadDatabaseUtcNowAsync();
        var expiresAt = databaseNow.AddSeconds(5);
        var orders = await SeedSeatRaceBatchAsync(orderCount, expiresAt);
        var outbox = new RecordingOutbox();

        var expiryTask = ReleaseSeatsAtDeadlineAsync(expiresAt);
        await WaitForDatabaseUtcAsync(expiresAt.AddMilliseconds(-75));
        var settlements = orders.Select(order => SettleWithRealInventoryAsync(outbox, order)).ToArray();
        var results = await Task.WhenAll(settlements);
        await expiryTask;

        for (var i = 0; i < orders.Count; i++)
        {
            var state = await ReadRaceStateAsync(orders[i]);
            if (state.Order.Status == OrderStatus.Paid)
            {
                Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
                Assert.Equal(InventoryUnitStatus.Sold, state.Inventory.Status);
                Assert.Equal(PaymentSettlementOutcome.Settled, results[i].Outcome);
                Assert.Equal(1, outbox.CountOf("payment.confirmed", orders[i].AttemptId));
                Assert.Equal(0, outbox.CountOf("payment.late_success_refund_pending", orders[i].AttemptId));
            }
            else
            {
                Assert.Equal(OrderStatus.LateSuccessRefundPending, state.Order.Status);
                Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
                Assert.Equal(InventoryUnitStatus.Available, state.Inventory.Status);
                Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, results[i].Outcome);
                Assert.Equal(0, outbox.CountOf("payment.confirmed", orders[i].AttemptId));
                Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", orders[i].AttemptId));
            }
        }
    }

    [PostgresFact]
    public async Task VerifiedSuccess_AfterAttemptResolved_IsAlreadyResolvedWithoutOutbox()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");
        var paidAt = (await ReadStateAsync(seeded)).Attempt.PaidAt;

        // Provider gửi thêm một success KHÁC event key cho cùng attempt.
        var replay = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");

        Assert.Equal(PaymentSettlementOutcome.AlreadyResolved, replay.Outcome);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
        Assert.Equal(paidAt, state.Attempt.PaidAt);
        Assert.Equal(1, outbox.CountOf("payment.confirmed", seeded.AttemptId));
        Assert.Equal(1, inventory.MarkSoldCalls);
    }

    [PostgresFact]
    public async Task VerifiedSuccess_WhenShowCancelled_ParksLateSuccessWithoutSellingInventory()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var result = await SettleAsync(
            outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}", showIsSellable: false);

        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, result.Outcome);
        Assert.Equal(0, inventory.MarkSoldCalls);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
        Assert.Null(state.Attempt.PaidAt);
        Assert.Equal(OrderStatus.LateSuccessRefundPending, state.Order.Status);
        Assert.Null(state.Order.PaidAt);
        Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", seeded.AttemptId));
        Assert.Equal(0, outbox.CountOf("payment.confirmed", seeded.AttemptId));
    }

    [PostgresFact]
    public async Task VerifiedSuccess_WhenOrderExpired_ParksLateSuccessWithoutSellingInventory()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: true);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var result = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");

        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, result.Outcome);
        Assert.Equal(0, inventory.MarkSoldCalls);                          // KHÔNG bán lại inventory

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
        Assert.Null(state.Attempt.PaidAt);
        Assert.Equal(OrderStatus.LateSuccessRefundPending, state.Order.Status);
        Assert.Null(state.Order.PaidAt);
        Assert.Equal(HoldStatus.Active, state.Hold.Status);

        var exception = await ReadSingleExceptionAsync(seeded.AttemptId);
        Assert.Equal(PaymentExceptionTypes.LateSuccessRefundPending, exception.Type);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", seeded.AttemptId));
        Assert.Equal(0, outbox.CountOf("payment.confirmed", seeded.AttemptId));
    }

    [PostgresFact]
    public async Task VerifiedSecondCapture_WhenOriginalAttemptIsPaid_IsRecordedAsLateSuccessWithoutUniqueIndexFailure()
    {
        var second = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        await using (var booking = fixture.CreateBookingDb())
        {
            var order = await booking.Orders.SingleAsync(x => x.Id == second.OrderId);
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow.AddMinutes(-1);
            await booking.SaveChangesAsync();
        }

        await SeedPaidOriginalAttemptAsync(second.OrderId);
        var eventKey = $"paypal:{Guid.NewGuid():N}";
        var outbox = new RecordingOutbox();
        var result = await SettleAsync(outbox, new StubInventoryReservation(), second, eventKey,
            providerEventType: "PAYMENT.CAPTURE.COMPLETED");

        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, result.Outcome);
        Assert.NotNull(result.ExceptionId);
        Assert.Equal(0, outbox.CountOf("payment.confirmed", second.AttemptId));
        Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", second.AttemptId));

        await using var payments = fixture.CreatePaymentDb();
        var attempt = await payments.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == second.AttemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
        Assert.Equal("CAP-QUERY", attempt.ProviderTransactionReference);
        var exception = await payments.PaymentExceptions.AsNoTracking().SingleAsync(x => x.Id == result.ExceptionId);
        Assert.Equal(PaymentExceptionTypes.LateSuccessRefundPending, exception.Type);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.Equal(AmountMinor, exception.ActualAmountMinor);
        Assert.Equal(Currency, exception.ActualCurrency);
        Assert.Equal(eventKey, exception.ProviderEventKey);

        var providerEvent = await payments.ProviderEvents.AsNoTracking()
            .SingleAsync(x => x.ProviderEventKey == eventKey);
        Assert.Equal(second.AttemptId, providerEvent.PaymentAttemptId);
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", providerEvent.EventType);
        using var response = JsonDocument.Parse(providerEvent.ResponseJson!);
        Assert.Equal("late_success_refund_pending", response.RootElement.GetProperty("status").GetString());
        Assert.Equal(AmountMinor, response.RootElement.GetProperty("amountMinor").GetInt64());
        Assert.Equal(Currency, response.RootElement.GetProperty("currency").GetString());
    }

    [PostgresFact]
    public async Task OrderExpiryWorker_PersistsExpiredStatusForOverdueOrder()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: true);
        var services = new ServiceCollection();
        services.AddScoped(_ => fixture.CreateBookingDb());
        await using var provider = services.BuildServiceProvider();
        var worker = new OrderExpiryWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().Build(),
            NullLogger<OrderExpiryWorker>.Instance);

        int eligibleBefore;
        await using (var booking = fixture.CreateBookingDb())
            eligibleBefore = await booking.Orders.CountAsync(x =>
                x.Status == OrderStatus.PendingPayment && x.ExpiresAt <= DateTime.UtcNow);
        Assert.True(eligibleBefore > 0);

        var processed = await worker.RunCycleAsync(CancellationToken.None);
        Assert.Equal(eligibleBefore, processed);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(OrderStatus.Expired, state.Order.Status);
        Assert.Equal(PaymentStatus.Pending, state.Attempt.Status);
        Assert.Equal(HoldStatus.Active, state.Hold.Status);
        await using var after = fixture.CreateBookingDb();
        Assert.Equal(0, await after.Orders.CountAsync(x =>
            x.Status == OrderStatus.PendingPayment && x.ExpiresAt <= DateTime.UtcNow));
    }

    [PostgresFact]
    public async Task VerifiedSuccess_AmountOrCurrencyMismatch_ParksMoneyDetailsForReview()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var amountMismatchEvent = $"paypal:{Guid.NewGuid():N}";
        var badAmount = await SettleAsync(outbox, inventory, seeded,
            amountMismatchEvent, amountMinor: AmountMinor + 1);

        Assert.Equal(PaymentSettlementOutcome.AmountMismatch, badAmount.Outcome);

        var amountException = await ReadSingleExceptionAsync(seeded.AttemptId);
        Assert.Equal(PaymentExceptionTypes.AmountMismatch, amountException.Type);
        Assert.Equal(AmountMinor, amountException.AmountMinor);
        Assert.Equal(AmountMinor + 1, amountException.ActualAmountMinor);
        Assert.Equal(Currency, amountException.ActualCurrency);
        Assert.Equal("PayPal", amountException.Provider);
        Assert.Equal(amountMismatchEvent, amountException.ProviderEventKey);
        Assert.Equal("test", amountException.CreatedBy);

        var currencySeeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var badCurrency = await SettleAsync(outbox, inventory, currencySeeded,
            $"paypal:{Guid.NewGuid():N}", currency: "USD");
        Assert.Equal(PaymentSettlementOutcome.AmountMismatch, badCurrency.Outcome);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Pending, state.Attempt.Status);
        Assert.True(state.Attempt.RequiresManualReview);
        Assert.Equal(OrderStatus.PendingPayment, state.Order.Status);
        Assert.Null(state.Order.PaidAt);
        Assert.Equal(0, inventory.MarkSoldCalls);
        Assert.Empty(outbox.EventsOfType("payment.confirmed"));
        Assert.Empty(outbox.EventsOfType("payment.late_success_refund_pending"));

        var currencyException = await ReadSingleExceptionAsync(currencySeeded.AttemptId);
        Assert.Equal(AmountMinor, currencyException.ActualAmountMinor);
        Assert.Equal("USD", currencyException.ActualCurrency);
    }

    [PostgresFact]
    public async Task VerifiedSuccess_ReferenceMismatch_ChangesNothing()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();

        var result = await SettleAsync(outbox, new StubInventoryReservation(), seeded,
            $"paypal:{Guid.NewGuid():N}", providerReference: "PP-ORDER-KHONG-DUNG");

        Assert.Equal(PaymentSettlementOutcome.ReferenceMismatch, result.Outcome);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Pending, state.Attempt.Status);
        Assert.Empty(outbox.Events);
    }

    /// <summary>
    /// Provider KHÔNG báo amount/currency (adapter đọc không được money): theo nguyên tắc
    /// "không đánh Paid từ dữ liệu chưa xác minh", transition phải TỪ CHỐI settle.
    /// Test này mã hoá fix đang được review: hiện tại DescribeMismatch coi null là "không so được"
    /// nên vẫn settle — sau fix phải không đổi state và không phát outbox.
    /// </summary>
    [PostgresFact]
    public async Task VerifiedSuccess_WithoutProviderMoney_DoesNotSettle()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var result = await SettleAsync(outbox, inventory, seeded,
            $"paypal:{Guid.NewGuid():N}", amountMinor: null, currency: null);

        Assert.NotEqual(PaymentSettlementOutcome.Settled, result.Outcome);
        Assert.NotEqual(PaymentSettlementOutcome.LateSuccessRefundPending, result.Outcome);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Pending, state.Attempt.Status);
        Assert.Null(state.Attempt.PaidAt);
        Assert.Equal(OrderStatus.PendingPayment, state.Order.Status);
        Assert.Null(state.Order.PaidAt);
        Assert.Equal(0, inventory.MarkSoldCalls);
        Assert.Empty(outbox.EventsOfType("payment.confirmed"));
        Assert.Empty(outbox.EventsOfType("payment.late_success_refund_pending"));
    }

    /// <summary>
    /// Unknown không mặc định là "đã resolved": nếu order VẪN bán được (PendingPayment, chưa hết hạn)
    /// thì verified success phải settle Paid. Test này mã hoá fix đang được review — hiện tại
    /// UnknownPendingReconciliation bị chặn sớm ở nhánh AlreadyResolved.
    /// </summary>
    [PostgresFact]
    public async Task VerifiedSuccess_OnUnknownAttemptStillPayable_SettlesPaidOnce()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.UnknownPendingReconciliation, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var result = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");

        Assert.Equal(PaymentSettlementOutcome.Settled, result.Outcome);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
        Assert.NotNull(state.Attempt.PaidAt);
        Assert.Equal(OrderStatus.Paid, state.Order.Status);
        Assert.Equal(HoldStatus.Converted, state.Hold.Status);
        Assert.Equal(1, inventory.MarkSoldCalls);
        Assert.Equal(1, outbox.CountOf("payment.confirmed", seeded.AttemptId));
        Assert.Empty(outbox.EventsOfType("payment.late_success_refund_pending"));
    }

    /// <summary>
    /// Attempt đã có exception chờ xử lý (late success/refund): lần verified success lặp lại
    /// chỉ được ACK — không tạo exception thứ hai, không phát outbox lần hai, không đổi state.
    /// </summary>
    [PostgresFact]
    public async Task VerifiedSuccess_WhenLateSuccessExceptionExists_AcksWithoutDuplicateArtifacts()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: true);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation();

        var first = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");
        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, first.Outcome);

        var replay = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");

        Assert.Contains(replay.Outcome, new[]
        {
            PaymentSettlementOutcome.LateSuccessRefundPending,
            PaymentSettlementOutcome.AlreadyResolved
        });

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
        Assert.Equal(OrderStatus.LateSuccessRefundPending, state.Order.Status);
        Assert.Equal(1, await CountExceptionsAsync(seeded.AttemptId));
        Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", seeded.AttemptId));
        Assert.Equal(0, outbox.CountOf("payment.confirmed", seeded.AttemptId));
        Assert.Equal(0, inventory.MarkSoldCalls);
    }

    [PostgresFact]
    public async Task VerifiedSuccess_WhenInventoryNoLongerOwned_BecomesLateSuccess()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation
        {
            MarkSoldFailure = new InvalidOperationException("hold không còn sở hữu đủ inventory")
        };

        var result = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");

        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, result.Outcome);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
        Assert.Equal(OrderStatus.LateSuccessRefundPending, state.Order.Status);
        Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", seeded.AttemptId));
    }

    [PostgresFact]
    public async Task VerifiedSuccess_WhenInventoryWriteFails_RollsBackTheSettlementTransaction()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var inventory = new StubInventoryReservation
        {
            MarkSoldFailure = new DbUpdateException("simulated inventory write failure")
        };

        var result = await SettleAsync(outbox, inventory, seeded, $"paypal:{Guid.NewGuid():N}");

        Assert.Equal(PaymentSettlementOutcome.InventoryUnavailable, result.Outcome);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Pending, state.Attempt.Status);
        Assert.Null(state.Attempt.PaidAt);
        Assert.Equal(OrderStatus.PendingPayment, state.Order.Status);
        await using var db = fixture.CreatePaymentDb();
        Assert.Empty(await db.ProviderEvents.Where(x => x.PaymentAttemptId == seeded.AttemptId).ToListAsync());
        Assert.Empty(outbox.Events);
    }

    // ------------------------------------------------------------------
    // Verified refund
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task VerifiedRefund_AppliesRefundedOnce_AndSecondCallIsAlreadyResolved()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Paid, orderExpired: false);
        var outbox = new RecordingOutbox();
        var exceptionId = await SeedRefundExceptionAsync(seeded.AttemptId);

        var first = await ApplyRefundAsync(outbox, exceptionId, "REF-1");
        var second = await ApplyRefundAsync(outbox, exceptionId, "REF-1");

        Assert.Equal(PaymentSettlementOutcome.Settled, first.Outcome);
        Assert.Equal(PaymentSettlementOutcome.AlreadyResolved, second.Outcome);

        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Refunded, state.Attempt.Status);
        Assert.NotNull(state.Attempt.RefundedAt);
        Assert.Equal(1, outbox.CountOf("payment.refunded", seeded.AttemptId));

        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionStatus.Refunded, exception.Status);
        Assert.Equal("REF-1", exception.ProviderRefundReference);
    }

    [PostgresFact]
    public async Task VerifiedRefund_OfDuplicateCapture_KeepsOrderPaidWhileOriginalAttemptRemainsPaid()
    {
        var duplicate = await SeedAsync(PaymentStatus.UnknownPendingReconciliation, orderExpired: false);
        await using (var booking = fixture.CreateBookingDb())
        {
            var order = await booking.Orders.SingleAsync(x => x.Id == duplicate.OrderId);
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow.AddMinutes(-1);
            await booking.SaveChangesAsync();
        }

        await using (var db = fixture.CreatePaymentDb())
        {
            db.PaymentAttempts.Add(new PaymentAttempt
            {
                Id = Guid.NewGuid(), OrderId = duplicate.OrderId, ActorId = Guid.NewGuid(),
                IdempotencyKey = $"original-{Guid.NewGuid():N}", Provider = "PayPal",
                ProviderReference = $"PP-ORIGINAL-{Guid.NewGuid():N}",
                ProviderTransactionReference = "CAP-ORIGINAL", AmountMinor = AmountMinor,
                Currency = Currency, Status = PaymentStatus.Paid, ExpiresAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow.AddMinutes(-2), PaidAt = DateTime.UtcNow.AddMinutes(-1)
            });
            await db.SaveChangesAsync();
        }

        var exceptionId = await SeedRefundExceptionAsync(duplicate.AttemptId);
        var outbox = new RecordingOutbox();
        var result = await ApplyRefundAsync(outbox, exceptionId, "REF-1");

        Assert.Equal(PaymentSettlementOutcome.Settled, result.Outcome);
        await using var verifyPayments = fixture.CreatePaymentDb();
        Assert.Equal(PaymentStatus.Refunded,
            (await verifyPayments.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == duplicate.AttemptId)).Status);
        await using var verifyBooking = fixture.CreateBookingDb();
        var orderState = await verifyBooking.Orders.AsNoTracking().SingleAsync(x => x.Id == duplicate.OrderId);
        Assert.Equal(OrderStatus.Paid, orderState.Status);
        var refundEvent = Assert.Single(outbox.Events);
        Assert.Equal("payment.refunded", refundEvent.EventType);
        using var payload = JsonDocument.Parse(refundEvent.PayloadJson);
        Assert.Equal(exceptionId, payload.RootElement.GetProperty("exceptionId").GetGuid());
        Assert.True(payload.RootElement.GetProperty("orderRemainsPaid").GetBoolean());
    }

    [PostgresFact]
    public async Task ConcurrentRefundsOfOriginalAndExtraCapture_SerializeOnOrder_AndEndRefunded()
    {
        var extra = await SeedAsync(PaymentStatus.UnknownPendingReconciliation, orderExpired: false);
        await using (var booking = fixture.CreateBookingDb())
        {
            var order = await booking.Orders.SingleAsync(x => x.Id == extra.OrderId);
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow.AddMinutes(-1);
            await booking.SaveChangesAsync();
        }
        var originalAttemptId = await SeedPaidOriginalAttemptAsync(extra.OrderId);
        var extraException = await SeedRefundExceptionAsync(extra.AttemptId);
        var originalException = await SeedRefundExceptionAsync(originalAttemptId);
        var outbox = new RecordingOutbox();

        var results = await Task.WhenAll(
            ApplyRefundAsync(outbox, extraException, "REF-1"),
            ApplyRefundAsync(outbox, originalException, "REF-1"));

        Assert.All(results, result => Assert.Equal(PaymentSettlementOutcome.Settled, result.Outcome));
        await using var payments = fixture.CreatePaymentDb();
        Assert.All(await payments.PaymentAttempts.AsNoTracking()
                .Where(x => x.OrderId == extra.OrderId).ToListAsync(),
            attempt => Assert.Equal(PaymentStatus.Refunded, attempt.Status));
        await using var bookingVerify = fixture.CreateBookingDb();
        Assert.Equal(OrderStatus.Refunded,
            (await bookingVerify.Orders.AsNoTracking().SingleAsync(x => x.Id == extra.OrderId)).Status);
        Assert.Equal(2, outbox.Events.Count(x => x.EventType == "payment.refunded"));
    }

    [PostgresFact]
    public async Task ExtraCaptureRefund_LeavesOriginalQrScannable_UntilOriginalRefundRevokesIt()
    {
        var extra = await SeedAsync(PaymentStatus.Pending, orderExpired: false);
        var orderItemId = Guid.NewGuid();
        await using (var booking = fixture.CreateBookingDb())
        {
            var order = await booking.Orders.SingleAsync(x => x.Id == extra.OrderId);
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow.AddMinutes(-2);
            booking.OrderItems.Add(new OrderItem
            {
                Id = orderItemId,
                OrderId = extra.OrderId,
                TicketTypeId = Guid.NewGuid(),
                TicketTypeName = "Standard",
                UnitPriceMinor = AmountMinor,
                Quantity = 1
            });
            await booking.SaveChangesAsync();
        }
        var originalAttemptId = await SeedPaidOriginalAttemptAsync(extra.OrderId);
        var ticketId = await IssueTicketAsync(extra.OrderId);
        var ticket = await ReadTicketAsync(ticketId);
        var (signer, keyProvider, qrOptions) = CreateQrKeys();
        var qrToken = signer.Sign(ticketId, ticket.ShowId, ticket.TokenVersion,
            DateTimeOffset.UtcNow.AddHours(2)).Token;
        var (staffId, gateId) = await SeedCheckInAssignmentAsync(ticket.ShowId);

        var paymentOutbox = new RecordingOutbox();
        var lateSuccess = await SettleAsync(paymentOutbox, new StubInventoryReservation(), extra,
            $"paypal:{Guid.NewGuid():N}");
        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, lateSuccess.Outcome);

        var extraRefundException = await SeedRefundExceptionAsync(extra.AttemptId);
        var extraRefundOutbox = new RecordingOutbox();
        var extraRefund = await ApplyRefundAsync(extraRefundOutbox, extraRefundException, "REF-1");
        Assert.Equal(PaymentSettlementOutcome.Settled, extraRefund.Outcome);
        await ProcessRefundEventAsync(Assert.Single(extraRefundOutbox.Events));

        var afterExtraRefund = await ReadTicketAsync(ticketId);
        Assert.Equal(TicketStatus.Issued, afterExtraRefund.Status);
        Assert.Equal(1, afterExtraRefund.TokenVersion);
        Assert.Equal(CheckInResultCode.Accepted,
            (await ScanAsync(staffId, gateId, ticket.ShowId, qrToken, keyProvider, qrOptions)).Code);

        var originalRefundException = await SeedRefundExceptionAsync(originalAttemptId);
        var originalRefundOutbox = new RecordingOutbox();
        var originalRefund = await ApplyRefundAsync(originalRefundOutbox, originalRefundException, "REF-1");
        Assert.Equal(PaymentSettlementOutcome.Settled, originalRefund.Outcome);
        await ProcessRefundEventAsync(Assert.Single(originalRefundOutbox.Events));

        await using var verifyBooking = fixture.CreateBookingDb();
        Assert.Equal(OrderStatus.Refunded,
            (await verifyBooking.Orders.AsNoTracking().SingleAsync(x => x.Id == extra.OrderId)).Status);
        var afterOriginalRefund = await ReadTicketAsync(ticketId);
        Assert.Equal(TicketStatus.Revoked, afterOriginalRefund.Status);
        Assert.Equal(2, afterOriginalRefund.TokenVersion);
        Assert.Equal(CheckInResultCode.Revoked,
            (await ScanAsync(staffId, gateId, ticket.ShowId, qrToken, keyProvider, qrOptions)).Code);
    }

    [PostgresFact]
    public async Task RefundOfMultiTicketOrderWithMixedCheckIns_RevokesEveryTicketAndKeepsAcceptedHistory()
    {
        var seeded = await SeedAsync(PaymentStatus.Paid, orderExpired: false);
        Guid showId;
        await using (var booking = fixture.CreateBookingDb())
        {
            var order = await booking.Orders.SingleAsync(x => x.Id == seeded.OrderId);
            var hold = await booking.Holds.SingleAsync(x => x.Id == order.HoldId);
            showId = hold.ShowId;
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow.AddMinutes(-2);
            booking.OrderItems.Add(new OrderItem
            {
                Id = Guid.NewGuid(), OrderId = order.Id, TicketTypeId = Guid.NewGuid(),
                TicketTypeName = "Standard", UnitPriceMinor = AmountMinor, Quantity = 2
            });
            await booking.SaveChangesAsync();
        }

        var ticketIds = await IssueTicketsAsync(seeded.OrderId, expectedCreated: 2);
        Assert.Equal(2, ticketIds.Length);
        var (staffId, gateId) = await SeedCheckInAssignmentAsync(showId);
        var (signer, keyProvider, qrOptions) = CreateQrKeys();
        var checkedInTicket = await ReadTicketAsync(ticketIds[0]);
        var accepted = await ScanAsync(staffId, gateId, showId,
            signer.Sign(checkedInTicket.Id, showId, checkedInTicket.TokenVersion,
                DateTimeOffset.UtcNow.AddHours(2)).Token,
            keyProvider, qrOptions);
        Assert.Equal(CheckInResultCode.Accepted, accepted.Code);

        var exceptionId = await SeedRefundExceptionAsync(seeded.AttemptId);
        var outbox = new RecordingOutbox();
        Assert.Equal(PaymentSettlementOutcome.Settled,
            (await ApplyRefundAsync(outbox, exceptionId, "REF-1")).Outcome);
        await ProcessRefundEventAsync(Assert.Single(outbox.Events));

        await using var ticketing = fixture.CreateTicketingDb();
        var tickets = await ticketing.Tickets.AsNoTracking().Where(x => ticketIds.Contains(x.Id)).ToListAsync();
        Assert.Equal(2, tickets.Count);
        Assert.All(tickets, ticket =>
        {
            Assert.Equal(TicketStatus.Revoked, ticket.Status);
            Assert.Equal(2, ticket.TokenVersion);
        });

        await using var admission = fixture.CreateAdmissionDb();
        var checkIn = Assert.Single(await admission.CheckIns.AsNoTracking()
            .Where(x => ticketIds.Contains(x.TicketId)).ToListAsync());
        Assert.Equal(ticketIds[0], checkIn.TicketId);
        Assert.Equal(CheckInOutcome.Accepted, checkIn.Outcome);
    }

    [PostgresFact]
    public async Task VerifiedRefund_OnAttemptAlreadyRefunded_DoesNotWriteSecondOutbox()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Paid, orderExpired: false);
        var outbox = new RecordingOutbox();
        var firstException = await SeedRefundExceptionAsync(seeded.AttemptId);

        await ApplyRefundAsync(outbox, firstException, "REF-1");

        // Exception thứ hai trong cùng attempt (ví dụ late-success queue) — attempt đã Refunded.
        var secondException = await SeedLateSuccessExceptionAsync(seeded.AttemptId);
        var result = await ApplyRefundAsync(outbox, secondException, "REF-1");

        Assert.Equal(PaymentSettlementOutcome.AlreadyResolved, result.Outcome);
        Assert.Equal(1, outbox.CountOf("payment.refunded", seeded.AttemptId));
    }

    [PostgresTheory]
    [InlineData(RefundReason.BuyerRequested, false, -1_000L)]
    [InlineData(RefundReason.OrganizerCancelled, true, 0L)]
    public async Task VerifiedRefund_UsesOrderFeeRuleSnapshot_AndRefundsBuyerTotal(
        RefundReason reason, bool refundPlatformFee, long expectedOrganizerPayable)
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Paid, orderExpired: false);
        var now = DateTime.UtcNow;
        var oldPolicyId = Guid.NewGuid();
        var currentPolicyId = Guid.NewGuid();
        var oldRules = Enum.GetValues<RefundReason>()
            .ToDictionary(value => value.ToString(), value => value == reason && refundPlatformFee);
        var currentRules = Enum.GetValues<RefundReason>()
            .ToDictionary(value => value.ToString(), value => value == reason && !refundPlatformFee);

        await using (var booking = fixture.CreateBookingDb())
        {
            var current = await booking.FeePolicies.SingleOrDefaultAsync(x => x.Status == FeePolicyStatus.Active);
            if (current is not null)
            {
                current.Status = FeePolicyStatus.Retired;
                current.EffectiveTo = now;
            }

            var nextVersion = (await booking.FeePolicies.MaxAsync(x => (int?)x.Version) ?? 0) + 1;
            booking.FeePolicies.AddRange(
                new FeePolicy
                {
                    Id = oldPolicyId, Version = nextVersion, Status = FeePolicyStatus.Retired,
                    EffectiveFrom = now.AddDays(-1), EffectiveTo = now,
                    FeeType = PlatformFeeType.FixedPerOrder, FixedPerOrderMinor = 1_000,
                    VatEnabled = false, RoundingMode = FeeRoundingMode.HalfUp,
                    CurrencyCodesJson = JsonSerializer.Serialize(new[] { Currency }),
                    FeeBearer = FeeBearer.Organizer, RefundFeeRulesJson = JsonSerializer.Serialize(oldRules),
                    CreatedAt = now.AddDays(-1), PublishedAt = now.AddDays(-1)
                },
                new FeePolicy
                {
                    Id = currentPolicyId, Version = nextVersion + 1, Status = FeePolicyStatus.Active,
                    EffectiveFrom = now.AddMinutes(-1), FeeType = PlatformFeeType.FixedPerOrder,
                    FixedPerOrderMinor = 1_000, VatEnabled = false, RoundingMode = FeeRoundingMode.HalfUp,
                    CurrencyCodesJson = JsonSerializer.Serialize(new[] { Currency }),
                    FeeBearer = FeeBearer.Organizer, RefundFeeRulesJson = JsonSerializer.Serialize(currentRules),
                    CreatedAt = now.AddMinutes(-1), PublishedAt = now.AddMinutes(-1)
                });

            var order = await booking.Orders.SingleAsync(x => x.Id == seeded.OrderId);
            order.Status = OrderStatus.Paid;
            order.PaidAt = now;
            order.PlatformFeeMinor = 1_000;
            order.BuyerTotalMinor = AmountMinor;
            order.FeePolicyId = oldPolicyId;
            order.FeePolicyVersion = nextVersion;
            order.FeeBearer = FeeBearer.Organizer.ToString();
            order.FeeRoundingMode = FeeRoundingMode.HalfUp.ToString();
            order.FeeCalculationParametersJson = "{\"fixedPerOrderMinor\":1000}";
            order.RefundFeeRulesJson = JsonSerializer.Serialize(oldRules);
            order.OrganizerPayableMinor = AmountMinor - 1_000;
            order.PayoutStatus = PayoutStatus.Calculated;
            await booking.SaveChangesAsync();
        }

        var exceptionId = await SeedRefundExceptionAsync(seeded.AttemptId, reason);
        var outbox = new RecordingOutbox();
        var result = await ApplyRefundAsync(outbox, exceptionId, "REF-1");

        Assert.Equal(PaymentSettlementOutcome.Settled, result.Outcome);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Refunded, state.Attempt.Status);
        Assert.Equal(AmountMinor, state.Attempt.AmountMinor);
        Assert.Equal(AmountMinor, state.Order.BuyerTotalMinor);
        Assert.Equal(refundPlatformFee ? 1_000 : 0, state.Order.PlatformFeeRefundedMinor);
        Assert.Equal(expectedOrganizerPayable, state.Order.OrganizerPayableMinor);
        Assert.Equal(reason.ToString(), state.Attempt.RefundReason?.ToString());
    }

    [PostgresFact]
    public async Task VerifiedRefund_AfterPayoutConfirmed_IsRejectedWithoutStateChange()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Paid, orderExpired: false);
        var confirmedAt = DateTime.UtcNow;
        var payoutReference = $"PAYOUT-{Guid.NewGuid():N}";
        await using (var booking = fixture.CreateBookingDb())
        {
            var order = await booking.Orders.SingleAsync(x => x.Id == seeded.OrderId);
            order.Status = OrderStatus.Paid;
            order.OrganizerPayableMinor = AmountMinor;
            order.PayoutStatus = PayoutStatus.PayoutConfirmed;
            order.PayoutReference = payoutReference;
            order.PayoutConfirmedBy = Guid.NewGuid();
            order.PayoutConfirmedAt = confirmedAt;
            await booking.SaveChangesAsync();
        }

        var exceptionId = await SeedRefundExceptionAsync(seeded.AttemptId, RefundReason.BuyerRequested);
        var outbox = new RecordingOutbox();
        var result = await ApplyRefundAsync(outbox, exceptionId, "REF-1");

        Assert.Equal(PaymentSettlementOutcome.NotRefundable, result.Outcome);
        Assert.Equal("payout_confirmed_refund_blocked", result.Detail);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Paid, state.Attempt.Status);
        Assert.Equal(OrderStatus.Paid, state.Order.Status);
        Assert.Equal(PayoutStatus.PayoutConfirmed, state.Order.PayoutStatus);
        Assert.Equal(payoutReference, state.Order.PayoutReference);
        Assert.Empty(outbox.Events);
        await using var payments = fixture.CreatePaymentDb();
        Assert.Equal(PaymentExceptionStatus.Pending,
            (await payments.PaymentExceptions.AsNoTracking().SingleAsync(x => x.Id == exceptionId)).Status);
    }

    [PostgresFact]
    public async Task VerifiedRefund_OnNonRefundableAttempt_IsRejectedWithoutStateChange()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);
        var outbox = new RecordingOutbox();
        var exceptionId = await SeedRefundExceptionAsync(seeded.AttemptId);

        var result = await ApplyRefundAsync(outbox, exceptionId, "REF-1");

        Assert.Equal(PaymentSettlementOutcome.NotRefundable, result.Outcome);
        var state = await ReadStateAsync(seeded);
        Assert.Equal(PaymentStatus.Pending, state.Attempt.Status);
        Assert.Null(state.Attempt.RefundedAt);
        Assert.Empty(outbox.Events);
    }

    // ------------------------------------------------------------------
    // Ràng buộc DB mà dedup webhook/refund dựa vào
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task ProviderEventKey_IsUnique_SoWebhookReplayCannotDoubleProcess()
    {
        var eventKey = $"paypal:parity-{Guid.NewGuid():N}";
        await using (var first = fixture.CreatePaymentDb())
        {
            first.ProviderEvents.Add(new PaymentProviderEvent
            {
                Id = Guid.NewGuid(), ProviderEventKey = eventKey,
                ProviderReference = "PP-PARITY", CreatedAt = DateTime.UtcNow
            });
            await first.SaveChangesAsync();
        }

        await using (var duplicate = fixture.CreatePaymentDb())
        {
            duplicate.ProviderEvents.Add(new PaymentProviderEvent
            {
                Id = Guid.NewGuid(), ProviderEventKey = eventKey,
                ProviderReference = "PP-PARITY", CreatedAt = DateTime.UtcNow
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        }
    }

    [PostgresFact]
    public async Task RefundException_IsUniquePerAttemptAndType_SoRaceHasSingleWinner()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Paid, orderExpired: false);

        await using (var winner = fixture.CreatePaymentDb())
        {
            winner.PaymentExceptions.Add(NewRefundException(seeded.AttemptId, "race-key-a"));
            await winner.SaveChangesAsync();
        }

        await using (var loser = fixture.CreatePaymentDb())
        {
            loser.PaymentExceptions.Add(NewRefundException(seeded.AttemptId, "race-key-b"));
            await Assert.ThrowsAsync<DbUpdateException>(() => loser.SaveChangesAsync());
        }

        await using var verify = fixture.CreatePaymentDb();
        Assert.Equal(1, await verify.PaymentExceptions
            .CountAsync(x => x.PaymentAttemptId == seeded.AttemptId
                && x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation));
    }

    [PostgresFact]
    public async Task PendingAttemptPerOrder_IsUnique_ButResolvedAttemptsAreAllowed()
    {
        var seeded = await SeedAsync(attemptStatus: PaymentStatus.Pending, orderExpired: false);

        await using (var conflicting = fixture.CreatePaymentDb())
        {
            conflicting.PaymentAttempts.Add(NewAttempt(seeded.OrderId, PaymentStatus.Pending));
            await Assert.ThrowsAsync<DbUpdateException>(() => conflicting.SaveChangesAsync());
        }

        await using (var resolved = fixture.CreatePaymentDb())
        {
            resolved.PaymentAttempts.Add(NewAttempt(seeded.OrderId, PaymentStatus.Expired));
            await resolved.SaveChangesAsync();   // attempt đã resolved không bị chặn
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    [PostgresTheory]
    [InlineData(false, 12500, PaymentSettlementOutcome.Settled)]
    [InlineData(true, 12500, PaymentSettlementOutcome.LateSuccessRefundPending)]
    [InlineData(false, 999, PaymentSettlementOutcome.AmountMismatch)]
    public async Task RecordedWebhook_RetainsExceptionCorrelationWithoutReservingEventTwice(
        bool expired, long amount, PaymentSettlementOutcome expected)
    {
        var seeded = await SeedAsync(PaymentStatus.Pending, expired);
        var key = $"paypal:{Guid.NewGuid():N}";
        await using (var ingress = fixture.CreatePaymentDb())
        {
            ingress.ProviderEvents.Add(new PaymentProviderEvent
            {
                Id = Guid.NewGuid(), ProviderEventKey = key, ProviderReference = seeded.ProviderReference,
                PaymentAttemptId = seeded.AttemptId, EventType = "PAYMENT.CAPTURE.COMPLETED", CreatedAt = DateTime.UtcNow
            });
            await ingress.SaveChangesAsync();
        }
        var outbox = new RecordingOutbox();
        var result = await SettleAsync(outbox, new StubInventoryReservation(), seeded, eventKey: null,
            amountMinor: amount, recordedProviderEventKey: key);
        Assert.Equal(expected, result.Outcome);
        await using var read = fixture.CreatePaymentDb();
        Assert.Single(await read.ProviderEvents.Where(x => x.ProviderEventKey == key).ToListAsync());
        if (expected != PaymentSettlementOutcome.Settled)
        {
            Assert.Equal(key, (await ReadSingleExceptionAsync(seeded.AttemptId)).ProviderEventKey);
            if (expected == PaymentSettlementOutcome.AmountMismatch)
            {
                await SettleAsync(outbox, new StubInventoryReservation(), seeded, eventKey: null, amountMinor: amount);
                Assert.Equal(key, (await ReadSingleExceptionAsync(seeded.AttemptId)).ProviderEventKey);
            }
        }
        else
        {
            var replay = await SettleAsync(outbox, new StubInventoryReservation(), seeded, eventKey: null,
                recordedProviderEventKey: key);
            Assert.Equal(PaymentSettlementOutcome.AlreadyResolved, replay.Outcome);
            Assert.Single(outbox.EventsOfType("payment.confirmed"));
        }
    }

    private async Task<PaymentSettlementResult> SettleAsync(
        RecordingOutbox outbox, IInventoryReservationService inventory, Seeded seeded, string? eventKey,
        long? amountMinor = AmountMinor, string? currency = Currency, string? providerReference = null,
        bool showIsSellable = true, string? providerEventType = "PAYMENT.CAPTURE.COMPLETED",
        string? recordedProviderEventKey = null)
    {
        await using var db = fixture.CreatePaymentDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var service = new PaymentSettlementService(db, new BookingPaymentState(booking, uow), inventory, outbox, uow,
            NullLogger<PaymentSettlementService>.Instance, new StubShowAccessibilityChecker(showIsSellable));
        try
        {
            return await service.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
                seeded.AttemptId,
                providerReference ?? seeded.ProviderReference,
                eventKey,
                "CAP-QUERY",
                amountMinor,
                currency,
                Source: "test",
                ProviderEventType: providerEventType,
                RecordedProviderEventKey: recordedProviderEventKey), CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task LateSettlement_AfterSeatReclaimedAndExpirySweep_DoesNotSellOrIssueToOldBuyer()
    {
        var now = await ReadDatabaseUtcNowAsync();
        var old = Assert.Single(await SeedSeatRaceBatchAsync(1, now.AddMinutes(-1)));
        var replacementHoldId = Guid.NewGuid();
        var oldItemId = Guid.NewGuid();
        await using (var booking = fixture.CreateBookingDb())
        {
            var oldHold = await booking.Holds.SingleAsync(h => h.Id == old.HoldId);
            booking.OrderItems.Add(new OrderItem
            {
                Id = oldItemId, OrderId = old.OrderId, TicketTypeId = Guid.NewGuid(),
                Quantity = 1, UnitPriceMinor = AmountMinor,
                SeatAllocations = [new OrderItemSeatAllocation
                {
                    Id = Guid.NewGuid(), InventoryUnitId = old.InventoryUnitId,
                    TicketOrdinal = 1, SeatLabel = "A-1", SectionId = Guid.NewGuid(), MapVersionId = Guid.NewGuid()
                }]
            });
            booking.Holds.Add(new Hold
            {
                Id = replacementHoldId, ActorId = Guid.NewGuid(), ShowId = oldHold.ShowId,
                Status = HoldStatus.Active, ExpiresAt = now.AddMinutes(15), CreatedAt = now
            });
            await booking.SaveChangesAsync();
        }
        await using (var inventoryDb = fixture.CreateInventoryDb())
        await using (var uow = fixture.CreateUow())
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            var unit = await inventoryDb.InventoryUnits.AsNoTracking().SingleAsync(i => i.Id == old.InventoryUnitId);
            var inventory = new InventoryReservationService(inventoryDb, new NullAvailabilityNotifier(), uow);
            var held = await inventory.TryHoldSeatsAsync(unit.ShowId, [unit.Id], replacementHoldId,
                dbNow.AddMinutes(15), dbNow, CancellationToken.None);
            Assert.True(held.Success);
            await uow.CommitAsync(CancellationToken.None);
        }

        var services = new ServiceCollection();
        services.AddScoped(_ => fixture.CreateBookingDb());
        await using var provider = services.BuildServiceProvider();
        var worker = new OrderExpiryWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().Build(), NullLogger<OrderExpiryWorker>.Instance);
        var outbox = new RecordingOutbox();
        // Independent connections: order sweeper and settlement serialize on the order lock.
        var expiry = worker.RunCycleAsync(CancellationToken.None);
        var settlement = SettleWithRealInventoryAsync(outbox, old);
        await Task.WhenAll(expiry, settlement);
        Assert.Equal(PaymentSettlementOutcome.LateSuccessRefundPending, (await settlement).Outcome);
        var state = await ReadRaceStateAsync(old);
        Assert.Equal(InventoryUnitStatus.Held, state.Inventory.Status);
        Assert.Equal(replacementHoldId, state.Inventory.ActiveHoldId);
        Assert.Equal(OrderStatus.LateSuccessRefundPending, state.Order.Status);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, state.Attempt.Status);
        Assert.Equal(0, outbox.CountOf("payment.confirmed", old.AttemptId));
        Assert.Equal(1, outbox.CountOf("payment.late_success_refund_pending", old.AttemptId));
        await using var tickets = fixture.CreateTicketingDb();
        await using var bookingRead = fixture.CreateBookingDb();
        await using var issuerUow = fixture.CreateUow();
        var issuer = new TicketIssuer(tickets, new OrderTicketingReader(bookingRead, issuerUow),
            new OrderSeatAllocationReader(bookingRead), issuerUow, outbox,
            new InMemoryInboxRepository(), NullLogger<TicketIssuer>.Instance);
        await Assert.ThrowsAsync<OutboxPermanentException>(() => issuer.IssueForPaidOrderAsync(old.OrderId, CancellationToken.None));
        await using var verifyTickets = fixture.CreateTicketingDb();
        Assert.Empty(await verifyTickets.Tickets.Where(t => t.OrderItemId == oldItemId).ToListAsync());
        await using var verifyBooking = fixture.CreateBookingDb();
        Assert.Equal(old.InventoryUnitId, (await verifyBooking.OrderItemSeatAllocations.SingleAsync(a => a.OrderItemId == oldItemId)).InventoryUnitId);
    }

    [PostgresFact]
    public async Task SeatSnapshotMigration_PreservesHistoricalOrdersAndTickets_AndGuardsDowngrade()
    {
        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString)
        { Database = $"show_snapshot_upgrade_{Guid.NewGuid():N}", Pooling = false }.ConnectionString;
        await using var booking = new BookingDbContext(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connection).Options);
        await using var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(connection).Options);
        await using var ticketing = new TicketingDbContext(new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(connection).Options);
        try
        {
            await inventory.Database.MigrateAsync();
            await booking.GetService<IMigrator>().MigrateAsync("20261021125947_PreserveHistoricalSeatAllocations");
            await ticketing.Database.MigrateAsync();
            var now = DateTime.SpecifyKind(DateTime.UtcNow.AddMinutes(-1), DateTimeKind.Utc);
            var allocations = new List<OrderItemSeatAllocation>();
            Guid expiredOrderId = default;
            Guid expiredTicketTypeId = default;
            foreach (var status in new[] { OrderStatus.Paid, OrderStatus.Expired, OrderStatus.Refunded })
            {
                var holdId = Guid.NewGuid();
                var actorId = Guid.NewGuid();
                var showId = Guid.NewGuid();
                var itemId = Guid.NewGuid();
                var orderId = Guid.NewGuid();
                var ticketTypeId = Guid.NewGuid();
                var feePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20");
                // The database is migrated only to 20261021125947_PreserveHistoricalSeatAllocations,
                // which predates the current EF model (orders.EventId/ShowId/ShowEndAt were added by
                // 20261212095439_AddOrderShowContext). Write the historical rows with SQL that matches
                // the schema actually present at this migration target instead of SaveChangesAsync,
                // whose INSERT would reference columns that do not exist yet.
                await booking.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO holds ("Id", "ShowId", "ActorId", "Status", "ExpiresAt", "IdempotencyKey", "CreatedAt")
                    VALUES ({holdId}, {showId}, {actorId}, {nameof(HoldStatus.Converted)}, {now}, NULL, {now});
                    """);
                await booking.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO orders ("Id", "HoldId", "ActorId", "Status", "AmountMinor", "Currency",
                        "TicketSubtotalMinor", "PlatformFeeMinor", "PlatformFeeRefundedMinor", "VatOnFeeMinor",
                        "BuyerTotalMinor", "FeeBearer", "FeePolicyId", "FeePolicyVersion", "ExpiresAt", "PaidAt", "CreatedAt")
                    VALUES ({orderId}, {holdId}, {actorId}, {status.ToString()}, {AmountMinor}, {Currency},
                        {AmountMinor}, 0, 0, 0, {AmountMinor}, {nameof(FeeBearer.Organizer)},
                        {feePolicyId}, 0, {now},
                        {(status == OrderStatus.Expired ? (DateTime?)null : now)}, {now});
                    """);
                await booking.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO order_items ("Id", "OrderId", "TicketTypeId", "TicketTypeName", "UnitPriceMinor", "Quantity")
                    VALUES ({itemId}, {orderId}, {ticketTypeId}, NULL, {AmountMinor}, 1);
                    """);
                var allocation = new OrderItemSeatAllocation { Id = Guid.NewGuid(), OrderItemId = itemId,
                    ShowId = showId, InventoryUnitId = Guid.NewGuid(), TicketOrdinal = 1,
                    SeatLabel = "A-1", SectionId = Guid.NewGuid(), MapVersionId = Guid.NewGuid() };
                allocations.Add(allocation);
                inventory.InventoryUnits.Add(new InventoryUnit { Id = allocation.InventoryUnitId, ShowId = allocation.ShowId,
                    TicketTypeId = ticketTypeId, SeatDefinitionId = Guid.NewGuid(), RowLabel = "A", SeatNumber = "1",
                    Status = status == OrderStatus.Expired ? InventoryUnitStatus.Available : InventoryUnitStatus.Sold });
                await inventory.SaveChangesAsync();
                // Write the real pre-expand schema: ShowId/ReleasedAt do not exist yet.
                await booking.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO order_item_seat_allocations ("Id", "OrderItemId", "TicketOrdinal", "InventoryUnitId", "SeatLabel", "SectionId", "MapVersionId")
                    VALUES ({allocation.Id}, {itemId}, 1, {allocation.InventoryUnitId}, {allocation.SeatLabel}, {allocation.SectionId}, {allocation.MapVersionId});
                    """);
                if (status == OrderStatus.Expired) { expiredOrderId = orderId; expiredTicketTypeId = ticketTypeId; }
                else ticketing.Tickets.Add(new Ticket { Id = Guid.NewGuid(), OrderItemId = itemId, Ordinal = 1,
                    ActorId = actorId, ShowId = showId, InventoryUnitId = allocation.InventoryUnitId,
                    SeatLabel = allocation.SeatLabel, SectionId = allocation.SectionId, MapVersionId = allocation.MapVersionId,
                    Status = status == OrderStatus.Paid ? TicketStatus.Issued : TicketStatus.Revoked, TokenVersion = 1, CreatedAt = now });
            }
            await ticketing.SaveChangesAsync();
            await booking.Database.MigrateAsync();
            var after = await booking.OrderItemSeatAllocations.AsNoTracking().ToListAsync();
            Assert.Equal(3, after.Count);
            foreach (var original in allocations)
            {
                var saved = after.Single(a => a.Id == original.Id);
                Assert.Equal(original.ShowId, saved.ShowId);
                Assert.Equal(original.InventoryUnitId, saved.InventoryUnitId);
                Assert.Equal(original.SeatLabel, saved.SeatLabel);
                Assert.Equal(original.SectionId, saved.SectionId);
                Assert.Equal(original.MapVersionId, saved.MapVersionId);
            }
            Assert.NotNull(after.Single(a => a.Id == allocations[1].Id).ReleasedAt);
            Assert.All(after.Where(a => a.Id != allocations[1].Id), a => Assert.Null(a.ReleasedAt));
            Assert.Equal(2, await ticketing.Tickets.CountAsync());
            var newItem = new OrderItem { Id = Guid.NewGuid(), OrderId = expiredOrderId, TicketTypeId = expiredTicketTypeId,
                Quantity = 1, UnitPriceMinor = AmountMinor };
            booking.OrderItems.Add(newItem);
            booking.OrderItemSeatAllocations.Add(new OrderItemSeatAllocation { Id = Guid.NewGuid(), OrderItemId = newItem.Id,
                ShowId = allocations[1].ShowId, TicketOrdinal = 1, InventoryUnitId = allocations[1].InventoryUnitId,
                SeatLabel = "A-1", SectionId = allocations[1].SectionId, MapVersionId = null, ReleasedAt = DateTime.UtcNow });
            await booking.SaveChangesAsync();
            await Assert.ThrowsAsync<PostgresException>(() => booking.GetService<IMigrator>().MigrateAsync("20261021125947_PreserveHistoricalSeatAllocations"));
            Assert.Equal(4, await booking.OrderItemSeatAllocations.CountAsync());
            Assert.Equal(2, await ticketing.Tickets.CountAsync());
        }
        finally { await booking.Database.EnsureDeletedAsync(); }
    }

    private async Task<PaymentSettlementResult> SettleWithRealInventoryAsync(
        RecordingOutbox outbox, Seeded seeded)
    {
        await using var db = fixture.CreatePaymentDb();
        await using var booking = fixture.CreateBookingDb();
        await using var inventoryDb = fixture.CreateInventoryDb();
        var uow = fixture.CreateUow();
        var inventory = new InventoryReservationService(inventoryDb, new NullAvailabilityNotifier(), uow);
        var service = new PaymentSettlementService(db, new BookingPaymentState(booking, uow), inventory, outbox, uow,
            NullLogger<PaymentSettlementService>.Instance, new StubShowAccessibilityChecker(true));
        try
        {
            return await service.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
                seeded.AttemptId, seeded.ProviderReference, $"paypal:{Guid.NewGuid():N}", "CAP-RACE",
                AmountMinor, Currency, Source: "postgres-expiry-race"), CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private async Task<int> ReleaseSeatsAtDeadlineAsync(DateTime expiresAt)
    {
        await WaitForDatabaseUtcAsync(expiresAt);
        var now = await ReadDatabaseUtcNowAsync();
        await using var inventoryDb = fixture.CreateInventoryDb();
        var inventory = new InventoryReservationService(inventoryDb, new NullAvailabilityNotifier());
        return await inventory.ReleaseExpiredBatchAsync(100, now, CancellationToken.None);
    }

    private async Task<List<Seeded>> SeedSeatRaceBatchAsync(int count, DateTime expiresAt)
    {
        var rows = Enumerable.Range(0, count).Select(_ =>
        {
            var attemptId = Guid.NewGuid();
            var orderId = Guid.NewGuid();
            var holdId = Guid.NewGuid();
            var inventoryUnitId = Guid.NewGuid();
            var showId = Guid.NewGuid();
            var actorId = Guid.NewGuid();
            return (AttemptId: attemptId, OrderId: orderId, HoldId: holdId,
                InventoryUnitId: inventoryUnitId, ShowId: showId, ActorId: actorId,
                ProviderReference: $"PP-ORDER-{attemptId:N}");
        }).ToArray();

        var createdAt = await ReadDatabaseUtcNowAsync();
        await using (var booking = fixture.CreateBookingDb())
        {
            booking.Holds.AddRange(rows.Select(x => new Hold
            {
                Id = x.HoldId, ShowId = x.ShowId, ActorId = x.ActorId, Status = HoldStatus.Active,
                ExpiresAt = expiresAt, CreatedAt = createdAt
            }));
            booking.HoldItems.AddRange(rows.Select(x => new HoldItem
            {
                Id = Guid.NewGuid(), HoldId = x.HoldId, InventoryUnitId = x.InventoryUnitId,
                Quantity = 1, SelectionOrdinal = 1
            }));
            booking.Orders.AddRange(rows.Select(x => LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = x.OrderId, HoldId = x.HoldId, ActorId = x.ActorId,
                Status = OrderStatus.PendingPayment, AmountMinor = AmountMinor, Currency = Currency,
                ExpiresAt = expiresAt, CreatedAt = createdAt
            })));
            await booking.SaveChangesAsync();
        }

        await using (var payments = fixture.CreatePaymentDb())
        {
            payments.PaymentAttempts.AddRange(rows.Select(x => new PaymentAttempt
            {
                Id = x.AttemptId, OrderId = x.OrderId, ActorId = x.ActorId,
                IdempotencyKey = $"race-{x.AttemptId:N}", Provider = "PayPal",
                ProviderReference = x.ProviderReference, AmountMinor = AmountMinor, Currency = Currency,
                Status = PaymentStatus.Pending, ExpiresAt = expiresAt, CreatedAt = createdAt
            }));
            await payments.SaveChangesAsync();
        }

        await using (var inventory = fixture.CreateInventoryDb())
        {
            inventory.InventoryUnits.AddRange(rows.Select(x => new InventoryUnit
            {
                Id = x.InventoryUnitId, ShowId = x.ShowId, TicketTypeId = Guid.NewGuid(),
                SeatDefinitionId = Guid.NewGuid(), RowLabel = "A", SeatNumber = "1",
                Status = InventoryUnitStatus.Held, ActiveHoldId = x.HoldId,
                HoldExpiresAt = expiresAt, Version = 1
            }));
            await inventory.SaveChangesAsync();
        }

        return rows.Select(x => new Seeded(x.AttemptId, x.OrderId, x.HoldId,
            x.ProviderReference, x.InventoryUnitId)).ToList();
    }

    private async Task WaitForDatabaseUtcAsync(DateTime target)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (await ReadDatabaseUtcNowAsync(timeout.Token) < target)
            await Task.Delay(20, timeout.Token);
    }

    private async Task<DateTime> ReadDatabaseUtcNowAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT NOW()", connection);
        var value = (DateTime)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("PostgreSQL did not return its current time."));
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    private async Task<RaceState> ReadRaceStateAsync(Seeded seeded)
    {
        await using var payments = fixture.CreatePaymentDb();
        await using var booking = fixture.CreateBookingDb();
        await using var inventory = fixture.CreateInventoryDb();
        return new RaceState(
            await payments.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == seeded.AttemptId),
            await booking.Orders.AsNoTracking().SingleAsync(x => x.Id == seeded.OrderId),
            await inventory.InventoryUnits.AsNoTracking().SingleAsync(x => x.Id == seeded.InventoryUnitId));
    }

    /// <summary>
    /// Money/refund reference mặc định lấy đúng giá trị fixture đã seed (exception.AmountMinor = AmountMinor,
    /// currency = Currency, ProviderRefundReference = RefundReference) — caller chỉ override khi test negative.
    /// </summary>
    private async Task<PaymentSettlementResult> ApplyRefundAsync(
        RecordingOutbox outbox, Guid exceptionId, string providerRefundReference,
        long? amountMinor = null, string? currency = null)
    {
        await using var db = fixture.CreatePaymentDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var service = new PaymentSettlementService(db, new BookingPaymentState(booking, uow),
            new StubInventoryReservation(), outbox, uow, NullLogger<PaymentSettlementService>.Instance,
            new StubShowAccessibilityChecker(true));
        try
        {
            return await service.ApplyVerifiedRefundAsync(exceptionId, providerRefundReference,
                amountMinor ?? AmountMinor, currency ?? Currency, "test", CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task PaymentAttemptInvariantMigration_PreflightsLegacyRowsAndRecoversAfterCleanup()
    {
        const string previousMigration = "20261010112733_AddRefundProviderRequestId";
        const string latestMigration = "20261010113347_EnforcePaymentAttemptInvariants";
        var orderId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var duplicateId = Guid.NewGuid();
        var invalidId = Guid.NewGuid();

        await using (var down = fixture.CreatePaymentDb())
            await down.GetService<IMigrator>().MigrateAsync(previousMigration);

        Exception migrationFailure;
        try
        {
            await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
            {
                await connection.OpenAsync();
                foreach (var row in new[]
                {
                    (Id: firstId, OrderId: orderId, Status: "Paid", Amount: AmountMinor, Currency),
                    (Id: duplicateId, OrderId: orderId, Status: "Paid", Amount: AmountMinor, Currency),
                    (Id: invalidId, OrderId: Guid.NewGuid(), Status: "Expired", Amount: 0L, Currency: "JPY")
                })
                {
                    await using var insert = new NpgsqlCommand("""
                        INSERT INTO "payment_attempts"
                            ("Id", "OrderId", "ActorId", "IdempotencyKey", "Provider", "ProviderReference",
                             "AmountMinor", "Currency", "Status", "ExpiresAt", "CreatedAt")
                        VALUES (@id, @orderId, @actorId, @key, 'PayPal', @reference,
                                @amount, @currency, @status, @expiresAt, @createdAt)
                        """, connection);
                    insert.Parameters.AddWithValue("id", row.Id);
                    insert.Parameters.AddWithValue("orderId", row.OrderId);
                    insert.Parameters.AddWithValue("actorId", Guid.NewGuid());
                    insert.Parameters.AddWithValue("key", $"legacy-{row.Id:N}");
                    insert.Parameters.AddWithValue("reference", $"legacy-{row.Id:N}");
                    insert.Parameters.AddWithValue("amount", row.Amount);
                    insert.Parameters.AddWithValue("currency", row.Currency);
                    insert.Parameters.AddWithValue("status", row.Status);
                    insert.Parameters.AddWithValue("expiresAt", DateTime.UtcNow.AddHours(1));
                    insert.Parameters.AddWithValue("createdAt", DateTime.UtcNow);
                    await insert.ExecuteNonQueryAsync();
                }

                await using var duplicateCount = new NpgsqlCommand("""
                    SELECT COUNT(*) FROM "payment_attempts"
                    WHERE "OrderId" = @orderId AND "Status" = 'Paid'
                    """, connection);
                duplicateCount.Parameters.AddWithValue("orderId", orderId);
                Assert.Equal(2L, (long)(await duplicateCount.ExecuteScalarAsync())!);

                await using var invalidCount = new NpgsqlCommand("""
                    SELECT COUNT(*) FROM "payment_attempts"
                    WHERE "Id" = @id AND ("AmountMinor" <= 0 OR "Currency" NOT IN ('VND','USD','EUR','GBP'))
                    """, connection);
                invalidCount.Parameters.AddWithValue("id", invalidId);
                Assert.Equal(1L, (long)(await invalidCount.ExecuteScalarAsync())!);
            }

            await using var legacy = fixture.CreatePaymentDb();

            migrationFailure = await Assert.ThrowsAnyAsync<Exception>(
                () => legacy.GetService<IMigrator>().MigrateAsync(latestMigration));
        }
        finally
        {
            await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
            {
                await connection.OpenAsync();
                await using var cleanupRows = new NpgsqlCommand(
                    "DELETE FROM \"payment_attempts\" WHERE \"Id\" = ANY (@ids)", connection);
                cleanupRows.Parameters.AddWithValue("ids", new[] { firstId, duplicateId, invalidId });
                await cleanupRows.ExecuteNonQueryAsync();
            }

            await using var cleanup = fixture.CreatePaymentDb();
            await cleanup.GetService<IMigrator>().MigrateAsync();
        }

        var postgresFailure = Assert.IsType<PostgresException>(migrationFailure);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresFailure.SqlState);
        await using var retry = fixture.CreatePaymentDb();
        Assert.True(await retry.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE schemaname = current_schema()
                  AND indexname = 'IX_payment_attempts_OrderId_Paid'
            ) AS "Value"
            """).SingleAsync());
        Assert.True(await retry.Database.SqlQuery<bool>($"""
            SELECT bool_and(convalidated) AS "Value"
            FROM pg_constraint
            WHERE conrelid = 'payment_attempts'::regclass
              AND conname IN ('chk_payment_attempt_amount_positive', 'chk_payment_attempt_currency')
            """).SingleAsync());
    }

    private async Task<Guid> IssueTicketAsync(Guid orderId)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var issuer = new TicketIssuer(ticketing, new OrderTicketingReader(booking, uow), new OrderSeatAllocationReader(booking), uow,
            new InMemoryOutboxRepository(), new InMemoryInboxRepository(), NullLogger<TicketIssuer>.Instance);
        try
        {
            var result = await issuer.IssueForPaidOrderAsync(orderId, CancellationToken.None);
            Assert.Equal(1, result.Created);
        }
        finally
        {
            await uow.DisposeAsync();
        }

        await using var verify = fixture.CreateTicketingDb();
        await using var verifyBooking = fixture.CreateBookingDb();
        var itemIds = await verifyBooking.OrderItems.AsNoTracking()
            .Where(x => x.OrderId == orderId)
            .Select(x => x.Id)
            .ToArrayAsync();
        return await verify.Tickets.AsNoTracking()
            .Where(x => itemIds.Contains(x.OrderItemId))
            .Select(x => x.Id)
            .SingleAsync();
    }

    private async Task<Guid[]> IssueTicketsAsync(Guid orderId, int expectedCreated)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var issuer = new TicketIssuer(ticketing, new OrderTicketingReader(booking, uow), new OrderSeatAllocationReader(booking), uow,
            new InMemoryOutboxRepository(), new InMemoryInboxRepository(), NullLogger<TicketIssuer>.Instance);
        try
        {
            var result = await issuer.IssueForPaidOrderAsync(orderId, CancellationToken.None);
            Assert.Equal(expectedCreated, result.Created);
        }
        finally
        {
            await uow.DisposeAsync();
        }

        await using var verify = fixture.CreateTicketingDb();
        await using var verifyBooking = fixture.CreateBookingDb();
        var itemIds = await verifyBooking.OrderItems.AsNoTracking()
            .Where(x => x.OrderId == orderId).Select(x => x.Id).ToArrayAsync();
        return await verify.Tickets.AsNoTracking().Where(x => itemIds.Contains(x.OrderItemId))
            .OrderBy(x => x.Ordinal).Select(x => x.Id).ToArrayAsync();
    }

    private async Task<Ticket> ReadTicketAsync(Guid ticketId)
    {
        await using var db = fixture.CreateTicketingDb();
        return await db.Tickets.AsNoTracking().SingleAsync(x => x.Id == ticketId);
    }

    private async Task<(Guid StaffId, Guid GateId)> SeedCheckInAssignmentAsync(Guid showId)
    {
        var staffId = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await using var admission = fixture.CreateAdmissionDb();
        admission.Gates.Add(new Gate
        {
            Id = gateId,
            ShowId = showId,
            Code = $"G{Guid.NewGuid():N}"[..9],
            Name = "Test gate",
            Status = GateStatus.Active,
            CreatedBy = staffId,
            CreatedAt = now,
            UpdatedAt = now
        });
        await admission.SaveChangesAsync();
        await new CheckInAssignmentStore(admission).GrantAsync(
            new AssignmentGrantRequest(staffId, showId, gateId, Guid.NewGuid(), staffId,
                AdmissionPermissions.CheckInExecute, now.AddMinutes(-1), null),
            now, CancellationToken.None);
        return (staffId, gateId);
    }

    private static (TicketQrSigner Signer, ITicketQrKeyProvider Provider, AdmissionQrOptions Options) CreateQrKeys()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = Options.Create(new QrSigningOptions
        {
            Issuer = "urn:ticketing-platform:payment-refund-test",
            Audience = "admission-test",
            Keys = [new QrKeyOptions { Kid = "payment-refund-test", PrivateKeyPem = ecdsa.ExportPkcs8PrivateKeyPem() }]
        });
        var ring = new QrKeyRing(signing);
        return (new TicketQrSigner(ring, signing), new TicketQrKeyProvider(ring), new AdmissionQrOptions
        {
            Issuer = signing.Value.Issuer,
            Audience = signing.Value.Audience,
            ClockSkewSeconds = 0
        });
    }

    private async Task<CheckInOutcomeResult> ScanAsync(
        Guid staffId, Guid gateId, Guid showId, string qrToken,
        ITicketQrKeyProvider keyProvider, AdmissionQrOptions qrOptions)
    {
        await using var admission = fixture.CreateAdmissionDb();
        var uow = fixture.CreateUow();
        var service = new CheckInService(
            admission,
            uow,
            new TicketStateGuard(),
            keyProvider,
            new TestShowScheduleReader(),
            Options.Create(qrOptions),
            new CheckInAuthorizationService(new CheckInAssignmentStore(admission), new TestCurrentUser(staffId), TestStaffEligibility.AllowAll()),
            new CheckInIdempotencyStore(uow),
            TimeProvider.System,
            NullLogger<CheckInService>.Instance);
        return await service.ExecuteAsync(
            new CheckInRequest(showId, qrToken, gateId), Guid.NewGuid().ToString("N"), staffId,
            "payment-refund-e2e", CancellationToken.None);
    }

    private async Task ProcessRefundEventAsync(RecordedOutboxEvent recorded)
    {
        Assert.Equal("payment.refunded", recorded.EventType);
        var message = new OutboxMessage(Guid.NewGuid(), recorded.AggregateType, recorded.AggregateId,
            recorded.EventType, recorded.PayloadJson, DateTimeOffset.UtcNow, null, 0,
            DateTimeOffset.UtcNow, null, null);
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        await using var admission = fixture.CreateAdmissionDb();
        var uow = fixture.CreateUow();
        var revoker = new TicketRevoker(ticketing, new OrderTicketingReader(booking, uow), uow,
            new AdmissionAcceptedTicketLookup(admission), new InMemoryAuditLogWriter(),
            new InMemoryInboxRepository(), NullLogger<TicketRevoker>.Instance);
        try
        {
            await new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance)
                .HandleAsync(message, CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private sealed class TestCurrentUser(Guid userId) : ICurrentUserContext
    {
        public Guid? UserId => userId;
        public string? UserEmail => null;
        public string? AuthStrength => "test";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];
        public bool HasRole(string role) => false;
    }

    private sealed class TestShowScheduleReader : ICatalogShowScheduleReader
    {
        public Task<ShowScheduleDto?> GetScheduleAsync(Guid showId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ShowScheduleDto?>(new ShowScheduleDto(
                DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1), false));
    }

    private async Task<Seeded> SeedAsync(
        PaymentStatus attemptStatus, bool orderExpired, TimeSpan? expiresIn = null)
    {
        var attemptId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var expiresAt = expiresIn is { } duration
            ? DateTime.UtcNow.Add(duration)
            : orderExpired ? DateTime.UtcNow.AddMinutes(-5) : DateTime.UtcNow.AddMinutes(15);

        await using (var booking = fixture.CreateBookingDb())
        {
            booking.Holds.Add(new Hold
            {
                Id = holdId, ShowId = Guid.NewGuid(), ActorId = actorId, Status = HoldStatus.Active,
                ExpiresAt = expiresAt, CreatedAt = DateTime.UtcNow.AddMinutes(-30)
            });
            booking.HoldItems.Add(new HoldItem
            {
                Id = Guid.NewGuid(), HoldId = holdId, InventoryUnitId = Guid.NewGuid(), Quantity = 1
            });
            booking.HoldItems.Add(new HoldItem
            {
                Id = Guid.NewGuid(), HoldId = holdId, BucketId = Guid.NewGuid(), Quantity = 2
            });
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId, Status = OrderStatus.PendingPayment,
                AmountMinor = AmountMinor, Currency = Currency, ExpiresAt = expiresAt,
                CreatedAt = DateTime.UtcNow.AddMinutes(-30)
            }));
            await booking.SaveChangesAsync();
        }

        var providerReference = $"PP-ORDER-{attemptId:N}";
        await using (var db = fixture.CreatePaymentDb())
        {
            db.PaymentAttempts.Add(new PaymentAttempt
            {
                Id = attemptId, OrderId = orderId, ActorId = actorId,
                IdempotencyKey = $"seed-{attemptId:N}", Provider = "PayPal",
                ProviderReference = providerReference,
                ProviderTransactionReference = attemptStatus == PaymentStatus.Paid ? "CAP-SEEDED" : null,
                AmountMinor = AmountMinor, Currency = Currency, Status = attemptStatus,
                ExpiresAt = expiresAt, CreatedAt = DateTime.UtcNow.AddMinutes(-30),
                PaidAt = attemptStatus == PaymentStatus.Paid ? DateTime.UtcNow.AddMinutes(-20) : null
            });
            await db.SaveChangesAsync();
        }

        return new Seeded(attemptId, orderId, holdId, providerReference);
    }

    private async Task<Guid> SeedPaidOriginalAttemptAsync(Guid orderId)
    {
        var attemptId = Guid.NewGuid();
        await using var db = fixture.CreatePaymentDb();
        db.PaymentAttempts.Add(new PaymentAttempt
        {
            Id = attemptId,
            OrderId = orderId,
            ActorId = Guid.NewGuid(),
            IdempotencyKey = $"original-{attemptId:N}",
            Provider = "PayPal",
            ProviderReference = $"PP-ORIGINAL-{attemptId:N}",
            ProviderTransactionReference = $"CAP-ORIGINAL-{attemptId:N}",
            AmountMinor = AmountMinor,
            Currency = Currency,
            Status = PaymentStatus.Paid,
            ExpiresAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow.AddMinutes(-2),
            PaidAt = DateTime.UtcNow.AddMinutes(-1)
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedRefundExceptionAsync(Guid attemptId, RefundReason? refundReason = null)
    {
        var exception = NewRefundException(attemptId, $"refund-{Guid.NewGuid():N}");
        exception.ProviderRefundReference = "REF-1";
        exception.RefundReason = refundReason is { } reason
            ? Enum.Parse<PaymentRefundReason>(reason.ToString())
            : null;
        await using var db = fixture.CreatePaymentDb();
        exception.ProviderReference = await db.PaymentAttempts.AsNoTracking()
            .Where(x => x.Id == attemptId)
            .Select(x => x.ProviderReference)
            .SingleAsync();
        db.PaymentExceptions.Add(exception);
        await db.SaveChangesAsync();
        return exception.Id;
    }

    private async Task<Guid> SeedLateSuccessExceptionAsync(Guid attemptId)
    {
        var exception = new PaymentException
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attemptId,
            Type = PaymentExceptionTypes.LateSuccessRefundPending,
            AmountMinor = AmountMinor, ProviderReference = $"PP-ORDER-{attemptId:N}",
            Status = PaymentExceptionStatus.Pending, CreatedAt = DateTime.UtcNow
        };
        await using var db = fixture.CreatePaymentDb();
        db.PaymentExceptions.Add(exception);
        await db.SaveChangesAsync();
        return exception.Id;
    }

    private static PaymentException NewRefundException(Guid attemptId, string idempotencyKey) => new()
    {
        Id = Guid.NewGuid(), PaymentAttemptId = attemptId,
        Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
        IdempotencyKey = idempotencyKey, Reason = "customer request",
        AmountMinor = AmountMinor, ProviderReference = $"PP-ORDER-{attemptId:N}",
        ProviderRefundReference = "REF-PARITY",
        Status = PaymentExceptionStatus.Pending, CreatedAt = DateTime.UtcNow
    };

    private static PaymentAttempt NewAttempt(Guid orderId, PaymentStatus status)
    {
        var attemptId = Guid.NewGuid();
        return new PaymentAttempt
        {
            Id = attemptId, OrderId = orderId, ActorId = Guid.NewGuid(),
            IdempotencyKey = $"parity-{attemptId:N}", Provider = "PayPal",
            ProviderReference = $"PP-ORDER-{attemptId:N}", AmountMinor = AmountMinor, Currency = Currency,
            Status = status, ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow
        };
    }

    private async Task<PaymentState> ReadStateAsync(Seeded seeded)
    {
        await using var db = fixture.CreatePaymentDb();
        await using var booking = fixture.CreateBookingDb();
        var attempt = await db.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == seeded.AttemptId);
        var order = await booking.Orders.AsNoTracking().SingleAsync(x => x.Id == seeded.OrderId);
        var hold = await booking.Holds.AsNoTracking().SingleAsync(x => x.Id == seeded.HoldId);
        return new PaymentState(attempt, order, hold);
    }

    private async Task<PaymentException> ReadSingleExceptionAsync(Guid attemptId)
    {
        await using var db = fixture.CreatePaymentDb();
        return await db.PaymentExceptions.AsNoTracking().SingleAsync(x => x.PaymentAttemptId == attemptId);
    }

    private async Task<int> CountExceptionsAsync(Guid attemptId)
    {
        await using var db = fixture.CreatePaymentDb();
        return await db.PaymentExceptions.AsNoTracking().CountAsync(x => x.PaymentAttemptId == attemptId);
    }

    private async Task<PaymentException> ReadExceptionAsync(Guid exceptionId)
    {
        await using var db = fixture.CreatePaymentDb();
        return await db.PaymentExceptions.AsNoTracking().SingleAsync(x => x.Id == exceptionId);
    }

    private sealed record Seeded(Guid AttemptId, Guid OrderId, Guid HoldId, string ProviderReference,
        Guid InventoryUnitId = default);
    private sealed record PaymentState(PaymentAttempt Attempt, Order Order, Hold Hold);
    private sealed record RaceState(PaymentAttempt Attempt, Order Order, InventoryUnit Inventory);
}

/// <summary>
/// Catalog state check stand-in: Payment không có CatalogDbContext, chỉ hỏi qua
/// contract dùng chung với Booking/Inventory.
/// </summary>
internal sealed class StubShowAccessibilityChecker(bool result) : IShowAccessibilityChecker
{
    public Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult(result);
}

/// <summary>
/// Inventory double: bài test Payment chứng minh "có/không gọi MarkSold", không kiểm chứng
/// logic tồn kho (đã có test riêng của module Inventory trên PostgreSQL).
/// </summary>
internal sealed class StubInventoryReservation : IInventoryReservationService
{
    public int MarkSoldCalls { get; private set; }
    public Exception? MarkSoldFailure { get; init; }

    public Task MarkSoldAsync(Guid holdId, DateTime dbNow, IReadOnlyCollection<Guid> inventoryUnitIds,
        IReadOnlyDictionary<Guid, int> bucketQuantities, CancellationToken ct)
    {
        MarkSoldCalls++;
        return MarkSoldFailure is null
            ? Task.CompletedTask
            : Task.FromException(MarkSoldFailure);
    }

    public Task<ReserveSeatsResult> TryHoldSeatsAsync(Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds,
        Guid holdId, DateTime expiresAt, DateTime dbNow, CancellationToken ct) =>
        throw new NotSupportedException("Payment tests không giữ chỗ.");

    public Task<ReserveGaResult> TryHoldGaCapacityAsync(Guid showId, Guid bucketId, int quantity,
        Guid holdId, DateTime expiresAt, DateTime dbNow, CancellationToken ct) =>
        throw new NotSupportedException("Payment tests không giữ chỗ GA.");

    public Task ReleaseHoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct) =>
        throw new NotSupportedException("Payment tests không hủy hold.");

    public Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct) =>
        Task.FromResult(0);

    public Task<int> ReleaseExpiredGaBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct) =>
        Task.FromResult(0);

    public Task NotifySeatHoldAsync(Guid showId, IReadOnlyDictionary<Guid, long> versions,
        DateTime expiresAt, CancellationToken ct) => Task.CompletedTask;
}
