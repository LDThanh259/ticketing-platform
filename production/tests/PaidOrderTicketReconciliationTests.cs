using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Ticketing.Ticketing.Workers;
using Xunit;

namespace Ticketing.Api.Tests;

[Collection(TicketingPostgresCollection.Name)]
public sealed class PaidOrderTicketReconciliationTests(TicketPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<TicketPostgresFixture>
{
    public async Task InitializeAsync()
    {
        if (!fixture.Available) return;
        await fixture.ResetAsync();
        await using var ticketing = fixture.CreateTicketingDb();
        await ticketing.Database.ExecuteSqlRawAsync("DELETE FROM ticket_issuance_failures");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [PostgresFact]
    public async Task Reconciliation_QueuesMissingAndQuantityMismatchedOrdersForTheDedicatedWorker()
    {
        var complete = await SeedPaidOrderAsync(2);
        var missing = await SeedPaidOrderAsync(2);
        var mismatched = await SeedPaidOrderAsync(2);
        await AddTicketAsync(complete, 1);
        await AddTicketAsync(complete, 2);
        await AddTicketAsync(mismatched, 1);

        var outbox = new InMemoryOutboxRepository();
        await RunWorkerAsync(outbox: outbox);

        Assert.Equal(2, await CountTicketsAsync(complete.ItemId));
        Assert.Empty(await TicketIdsAsync(missing.ItemId));
        Assert.Equal([TicketIssuer.TicketId(mismatched.ItemId, 1)], await TicketIdsAsync(mismatched.ItemId));
        Assert.Equal(TicketIssuer.TicketId(mismatched.ItemId, 1), await TicketIdAsync(mismatched.ItemId, 1));
        var messages = await outbox.ClaimPendingAsync(10);
        Assert.Equal(2, messages.Count);
        Assert.All(messages, message => Assert.Equal("payment.confirmed", message.EventType));
        Assert.Equal(
            new[] { missing.OrderId, mismatched.OrderId }.OrderBy(id => id),
            messages.Select(message => JsonDocument.Parse(message.PayloadJson).RootElement.GetProperty("orderId").GetGuid()).OrderBy(id => id));
    }

    [PostgresFact]
    public async Task Reconciliation_QueuesOnceUntilTheTicketWorkerClearsItsScheduledMarker()
    {
        var order = await SeedPaidOrderAsync(2);
        await AddTicketAsync(order, 1);
        var outbox = new InMemoryOutboxRepository();

        await RunWorkerAsync(outbox: outbox);
        await RunWorkerAsync(outbox: outbox);
        await using (var ticketing = fixture.CreateTicketingDb())
        {
            var scheduled = await ticketing.TicketIssuanceFailures.SingleAsync();
            Assert.Equal(1, scheduled.AttemptCount);
            Assert.Equal("ticket_issuance_outbox_scheduled", scheduled.LastErrorCode);
        }

        var message = Assert.Single(await outbox.ClaimPendingAsync(10));
        await IssueThroughRabbitInboxAsync(order.OrderId, message.Id);
        Assert.Equal(2, await CountTicketsAsync(order.ItemId));
        await using (var ticketing = fixture.CreateTicketingDb())
            Assert.Empty(await ticketing.TicketIssuanceFailures.ToListAsync());

        Assert.Equal(2, (await TicketIdsAsync(order.ItemId)).Distinct().Count());
        await RunWorkerAsync(outbox: outbox);
        Assert.Empty(await outbox.ClaimPendingAsync(10));
    }

    [PostgresFact]
    public async Task Reconciliation_RecordsFailureWhenBookingOrderBecomesInvalidAfterTheBatchRead()
    {
        var order = await SeedPaidOrderAsync(1);
        BookingOrderTicketSnapshot staleSnapshot;
        await using (var booking = fixture.CreateBookingDb())
        {
            var reader = new BookingTicketDataReader(booking);
            staleSnapshot = Assert.Single(await reader.GetOrderTicketReconciliationBatchAsync(
                null, DateTime.UtcNow.AddHours(-24), 10));
            var stored = await booking.Orders.SingleAsync(item => item.Id == order.OrderId);
            stored.Status = OrderStatus.PendingPayment;
            await booking.SaveChangesAsync();
        }

        var outbox = new InMemoryOutboxRepository();
        await RunWorkerAsync(outbox: outbox, bookingReader: new StaleBookingTicketDataReader(staleSnapshot));

        Assert.Empty(await TicketIdsAsync(order.ItemId));
        var message = Assert.Single(await outbox.ClaimPendingAsync(10));
        Assert.Equal("payment.confirmed", message.EventType);
        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => IssueThroughRabbitInboxAsync(order.OrderId, message.Id));
        await using var ticketing = fixture.CreateTicketingDb();
        var scheduled = await ticketing.TicketIssuanceFailures.SingleAsync();
        Assert.Equal(order.OrderId, scheduled.OrderId);
        Assert.Equal("ticket_issuance_outbox_scheduled", scheduled.LastErrorCode);
    }

    [PostgresFact]
    public async Task Reconciliation_PaidToTicketDelayIncludesOrdersRefundedAfterPayment()
    {
        var order = await SeedPaidOrderAsync(1);
        await using (var booking = fixture.CreateBookingDb())
        {
            var stored = await booking.Orders.SingleAsync(item => item.Id == order.OrderId);
            stored.Status = OrderStatus.Refunded;
            await booking.SaveChangesAsync();
        }
        await AddTicketAsync(order, 1);

        var delaySeconds = 0d;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "Ticketing.Ticketing.Reconciliation"
                && instrument.Name == "ticketing_paid_to_ticket_delay_max_seconds")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "ticketing_paid_to_ticket_delay_max_seconds") delaySeconds = measurement;
        });
        listener.Start();

        await RunWorkerAsync();
        listener.RecordObservableInstruments();

        Assert.True(delaySeconds > 0);
    }

    private async Task RunWorkerAsync(
        InMemoryOutboxRepository? outbox = null,
        IBookingTicketDataReader? bookingReader = null)
    {
        await using var provider = CreateServices(outbox ?? new InMemoryOutboxRepository(), bookingReader);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ticketing:PaidWithoutTicketsAgeMinutes"] = "1",
            ["Ticketing:PaidTicketReconciliation:BatchSize"] = "2",
            ["Ticketing:PaidTicketReconciliation:MaxAttempts"] = "3"
        }).Build();
        var worker = new PaidOrderTicketReconciliationWorker(
            provider.GetRequiredService<IServiceScopeFactory>(), configuration,
            NullLogger<PaidOrderTicketReconciliationWorker>.Instance);

        await worker.RunOnceAsync(CancellationToken.None);
    }

    private ServiceProvider CreateServices(
        InMemoryOutboxRepository outbox,
        IBookingTicketDataReader? bookingReader)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => fixture.CreateBookingDb());
        services.AddScoped(_ => fixture.CreateTicketingDb());
        services.AddScoped<IBookingTicketDataReader>(provider => bookingReader
            ?? new BookingTicketDataReader(provider.GetRequiredService<BookingDbContext>()));
        services.AddScoped<ICrossModuleUnitOfWork>(_ => fixture.CreateUow());
        services.AddScoped<IOrderTicketingReader>(provider => new OrderTicketingReader(
            provider.GetRequiredService<BookingDbContext>(),
            provider.GetRequiredService<ICrossModuleUnitOfWork>()));
        services.AddScoped<IOrderSeatAllocationReader>(provider => new OrderSeatAllocationReader(
            provider.GetRequiredService<BookingDbContext>()));
        services.AddScoped<IOutboxRepository>(_ => outbox);
        services.AddScoped<IInboxRepository>(_ => new InMemoryInboxRepository());
        return services.BuildServiceProvider(validateScopes: true);
    }

    private async Task IssueThroughRabbitInboxAsync(Guid orderId, Guid messageId)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        var inbox = new PostgresInboxRepository(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = fixture.ConnectionString
            })
            .Build());
        var issuer = new TicketIssuer(
            ticketing, new OrderTicketingReader(booking, uow), new OrderSeatAllocationReader(booking), uow,
            new InMemoryOutboxRepository(), inbox, NullLogger<TicketIssuer>.Instance);
        try
        {
            await issuer.IssueForPaidOrderAsync(
                orderId, CancellationToken.None, PaymentConfirmedRabbitMqWorker.ConsumerName, messageId);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private async Task<SeededOrder> SeedPaidOrderAsync(int quantity)
    {
        var orderId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        await using var booking = fixture.CreateBookingDb();
        booking.Holds.Add(new Hold
        {
            Id = holdId, ShowId = showId, ActorId = actorId, Status = HoldStatus.Active,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-15)
        });
        booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId, HoldId = holdId, ActorId = actorId, Status = OrderStatus.Paid,
            AmountMinor = 100, Currency = "VND", ExpiresAt = DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow.AddMinutes(-15), PaidAt = DateTime.UtcNow.AddMinutes(-10)
        }));
        booking.OrderItems.Add(new OrderItem
        {
            Id = itemId, OrderId = orderId, TicketTypeId = Guid.NewGuid(),
            UnitPriceMinor = 100, Quantity = quantity
        });
        await booking.SaveChangesAsync();
        return new SeededOrder(orderId, itemId, showId, actorId, quantity);
    }

    private async Task AddTicketAsync(SeededOrder order, int ordinal)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        ticketing.Tickets.Add(new Ticket
        {
            Id = TicketIssuer.TicketId(order.ItemId, ordinal), OrderItemId = order.ItemId,
            Ordinal = ordinal, ShowId = order.ShowId, ActorId = order.ActorId,
            Status = TicketStatus.Issued, TokenVersion = 1, CreatedAt = DateTime.UtcNow
        });
        await ticketing.SaveChangesAsync();
    }

    private async Task<int> CountTicketsAsync(Guid itemId)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        return await ticketing.Tickets.CountAsync(ticket => ticket.OrderItemId == itemId);
    }

    private async Task<Guid> TicketIdAsync(Guid itemId, int ordinal)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        return await ticketing.Tickets.Where(ticket => ticket.OrderItemId == itemId && ticket.Ordinal == ordinal)
            .Select(ticket => ticket.Id).SingleAsync();
    }

    private async Task<Guid[]> TicketIdsAsync(Guid itemId)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        return await ticketing.Tickets.Where(ticket => ticket.OrderItemId == itemId)
            .OrderBy(ticket => ticket.Ordinal).Select(ticket => ticket.Id).ToArrayAsync();
    }

    private sealed record SeededOrder(Guid OrderId, Guid ItemId, Guid ShowId, Guid ActorId, int Quantity);

    private sealed class StaleBookingTicketDataReader(BookingOrderTicketSnapshot snapshot)
        : IBookingTicketDataReader
    {
        public Task<IReadOnlyDictionary<Guid, BookingTicketOrderDetails>> GetDetailsByOrderItemIdsAsync(
            IReadOnlyCollection<Guid> orderItemIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, BookingTicketOrderDetails>>(
                new Dictionary<Guid, BookingTicketOrderDetails>());

        public Task<IReadOnlyList<BookingOrderTicketSnapshot>> GetOrderTicketReconciliationBatchAsync(
            Guid? afterOrderId, DateTime recentPaidAtSince, int batchSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BookingOrderTicketSnapshot>>(
                afterOrderId is null ? [snapshot] : []);

        public Task<IReadOnlyList<Guid>> GetOrderItemIdsAsync(
            Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>(snapshot.Items.Select(item => item.Id).ToArray());
    }
}
