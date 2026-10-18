using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Hợp đồng của consumer <c>payment.confirmed</c> với outbox — những phần KHÔNG cần DB.
///
/// Phần invariant DB (chỉ Paid, số vé đúng, unique constraint, concurrency) nằm ở
/// <see cref="TicketIssuancePostgresTests"/> trên PostgreSQL thật. Ở đây chứng minh:
///   - payload hỏng ⇒ <see cref="OutboxPermanentException"/> (quarantine), không nuốt;
///   - KHÔNG được coi event là thành công khi phát hành chưa xong;
///   - kết hợp với RoutingOutboxPublisher thật: lỗi giữa lúc phát hành và lúc ghi inbox
///     không làm MẤT vé, và chỉ đánh dấu processed sau khi consumer thành công.
/// </summary>
[Collection(TicketingPostgresCollection.Name)]
public sealed class PaymentConfirmedConsumerTests
{
    [Fact]
    public async Task MalformedPayload_IsQuarantined_NotSwallowed()
    {
        var issuer = new RecordingIssuer();
        var consumer = new PaymentConfirmedConsumer(issuer, NullLogger<PaymentConfirmedConsumer>.Instance);

        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message("\"{ this is not json\""), CancellationToken.None));
        Assert.Empty(issuer.Calls);
    }

    [Fact]
    public async Task NullJsonLiteral_IsQuarantined()
    {
        var issuer = new RecordingIssuer();
        var consumer = new PaymentConfirmedConsumer(issuer, NullLogger<PaymentConfirmedConsumer>.Instance);

        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message("null"), CancellationToken.None));
        Assert.Empty(issuer.Calls);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"attemptId\":\"11111111-1111-1111-1111-111111111111\"}")]
    [InlineData("{\"orderId\":null}")]
    [InlineData("{\"orderId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public async Task PayloadWithoutUsableOrderId_IsQuarantined(string payload)
    {
        var issuer = new RecordingIssuer();
        var consumer = new PaymentConfirmedConsumer(issuer, NullLogger<PaymentConfirmedConsumer>.Instance);

        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message(payload), CancellationToken.None));
        Assert.Empty(issuer.Calls);
    }

    [Fact]
    public async Task ValidPayload_DelegatesToTheIssuer_WithTheOrderIdFromTheEvent()
    {
        var issuer = new RecordingIssuer();
        var consumer = new PaymentConfirmedConsumer(issuer, NullLogger<PaymentConfirmedConsumer>.Instance);
        var orderId = Guid.NewGuid();

        await consumer.HandleAsync(
            Message(JsonSerializer.Serialize(new { attemptId = Guid.NewGuid(), orderId })),
            CancellationToken.None);

        Assert.Equal([orderId], issuer.Calls);
    }

    [Fact]
    public async Task IssuerFailure_Propagates_SoTheOutboxIsNotMarkedProcessed()
    {
        var issuer = new RecordingIssuer { Failure = new OutboxPermanentException("order is not Paid") };
        var consumer = new PaymentConfirmedConsumer(issuer, NullLogger<PaymentConfirmedConsumer>.Instance);

        // Không nuốt exception: publisher chỉ đánh dấu inbox SAU khi HandleAsync trả về.
        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message(ValidPayload()), CancellationToken.None));
    }

    // ------------------------------------------------------------------
    // Tích hợp với RoutingOutboxPublisher thật trên PostgreSQL
    // ------------------------------------------------------------------

    [PostgresFact]
    public async Task FailureBetweenIssuanceAndInboxMark_RollsBackTickets_AndRetryIssuesOnce()
    {
        var fixture = new TicketPostgresFixture();
        await fixture.InitializeAsync();
        await fixture.ResetAsync();
        try
        {
            var seeded = await SeedPaidOrderAsync(fixture, 2, 3);
            var message = Message(JsonSerializer.Serialize(new { attemptId = Guid.NewGuid(), orderId = seeded }));

            // Lần 1: lỗi ghi inbox cùng transaction phải rollback cả vé lẫn inbox.
            var brokenInbox = new FailingInboxRepository();
            var first = BuildPublisher(fixture, brokenInbox);
            await Assert.ThrowsAsync<InboxWriteException>(
                () => first.PublishAsync(message, CancellationToken.None));
            // Ghi inbox lỗi ⇒ message chưa processed, và vé cũng chưa được commit.
            Assert.Single(brokenInbox.Attempts);
            Assert.False(await brokenInbox.IsProcessedAsync(
                PaymentConfirmedConsumer.ConsumerName, message.Id.ToString("n"), CancellationToken.None));
            Assert.Empty(await ReadTicketsAsync(fixture, seeded));

            // Lần 2: retry tạo đủ vé và commit inbox trong cùng transaction.
            var workingInbox = new InMemoryInboxRepository();
            var second = BuildPublisher(fixture, workingInbox);
            await second.PublishAsync(message, CancellationToken.None);
            Assert.Equal(5, (await ReadTicketsAsync(fixture, seeded)).Count);
            Assert.True(await workingInbox.IsProcessedAsync(
                PaymentConfirmedConsumer.ConsumerName, message.Id.ToString("n"), CancellationToken.None));

            // Lần 3: giao lại cùng message (duplicate delivery) — inbox chặn, không phát hành lại.
            await second.PublishAsync(message, CancellationToken.None);
            Assert.Equal(5, (await ReadTicketsAsync(fixture, seeded)).Count);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    private static RoutingOutboxPublisher BuildPublisher(
        TicketPostgresFixture fixture, IInboxRepository inbox)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<TicketingDbContext>(_ => fixture.CreateTicketingDb());
        services.AddScoped<BookingDbContext>(_ => fixture.CreateBookingDb());
        services.AddScoped<ICrossModuleUnitOfWork>(_ => fixture.CreateUow());
        services.AddScoped<IInboxRepository>(_ => inbox);
        services.AddScoped<IOrderSeatAllocationReader>(sp =>
            new OrderSeatAllocationReader(sp.GetRequiredService<BookingDbContext>()));
        services.AddScoped<IOrderTicketingReader>(sp => new OrderTicketingReader(
            sp.GetRequiredService<BookingDbContext>(), sp.GetRequiredService<ICrossModuleUnitOfWork>()));
        services.AddScoped<ITicketIssuer>(sp => new TicketIssuer(
            sp.GetRequiredService<TicketingDbContext>(),
            sp.GetRequiredService<IOrderTicketingReader>(),
            sp.GetRequiredService<IOrderSeatAllocationReader>(),
            sp.GetRequiredService<ICrossModuleUnitOfWork>(),
            new InMemoryOutboxRepository(),
            sp.GetRequiredService<IInboxRepository>(),
            NullLogger<TicketIssuer>.Instance));
        services.AddScoped<IOutboxMessageConsumer, PaymentConfirmedConsumer>();
        var provider = services.BuildServiceProvider();

        return new RoutingOutboxPublisher(
            provider.GetRequiredService<IServiceScopeFactory>(), inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);
    }

    private static async Task<Guid> SeedPaidOrderAsync(TicketPostgresFixture fixture, params int[] quantities)
    {
        var orderId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        await using var db = fixture.CreateBookingDb();
        db.Holds.Add(new Hold
        {
            Id = holdId, ShowId = Guid.NewGuid(), ActorId = Guid.NewGuid(), Status = HoldStatus.Active,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        });
        db.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId, HoldId = holdId, ActorId = Guid.NewGuid(), Status = OrderStatus.Paid,
            AmountMinor = 1000, Currency = "VND", ExpiresAt = DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow.AddMinutes(-5), PaidAt = DateTime.UtcNow.AddMinutes(-1)
        }));
        foreach (var quantity in quantities)
        {
            db.OrderItems.Add(new OrderItem
            {
                Id = Guid.NewGuid(), OrderId = orderId, TicketTypeId = Guid.NewGuid(),
                UnitPriceMinor = 1000, Quantity = quantity
            });
        }
        await db.SaveChangesAsync();
        return orderId;
    }

    private static async Task<List<Ticket>> ReadTicketsAsync(TicketPostgresFixture fixture, Guid orderId)
    {
        await using var booking = fixture.CreateBookingDb();
        var itemIds = await booking.OrderItems.AsNoTracking()
            .Where(x => x.OrderId == orderId).Select(x => x.Id).ToArrayAsync();
        await using var ticketing = fixture.CreateTicketingDb();
        return await ticketing.Tickets.AsNoTracking()
            .Where(x => itemIds.Contains(x.OrderItemId)).ToListAsync();
    }

    private static string ValidPayload() => JsonSerializer.Serialize(new { orderId = Guid.NewGuid() });

    private static OutboxMessage Message(string payloadJson) => new(
        Id: Guid.NewGuid(),
        AggregateType: "payment",
        AggregateId: Guid.NewGuid().ToString(),
        EventType: "payment.confirmed",
        PayloadJson: payloadJson,
        OccurredAt: DateTimeOffset.UtcNow,
        PublishedAt: null,
        Attempts: 0,
        NextAttemptAt: DateTimeOffset.UtcNow,
        LeaseUntil: null,
        LastError: null);

    private sealed class RecordingIssuer : ITicketIssuer
    {
        public List<Guid> Calls { get; } = [];
        public Exception? Failure { get; set; }

        public Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct)
        {
            Calls.Add(orderId);
            return Failure is null
                ? Task.FromResult(new TicketIssuanceResult(1, 0))
                : Task.FromException<TicketIssuanceResult>(Failure);
        }
    }

    private sealed class InboxWriteException(string message) : Exception(message);

    /// <summary>
    /// Inbox ghi thử rồi HỎNG — mô phỏng crash/DB lỗi NGAY SAU khi consumer đã phát hành vé.
    /// Không có gì được ghi bền vững ⇒ publisher phải ném lỗi lên cho worker retry.
    /// </summary>
    private sealed class FailingInboxRepository : IInboxRepository
    {
        private readonly InMemoryInboxRepository _inner = new();

        public List<string> Attempts { get; } = [];

        public Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null,
            CancellationToken cancellationToken = default)
        {
            Attempts.Add($"{consumer}:{messageId}");
            throw new InboxWriteException("inbox unavailable after issuance");
        }

        public Task<bool> IsProcessedAsync(string consumer, string messageId,
            CancellationToken cancellationToken = default) =>
            _inner.IsProcessedAsync(consumer, messageId, cancellationToken);
    }
}
