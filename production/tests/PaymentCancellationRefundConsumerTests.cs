using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;
using Ticketing.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class PaymentCancellationRefundConsumerTests
{
    [Fact]
    public async Task EventCancelled_QueuesOneRefundWithCancellationReason_Idempotently()
    {
        var database = Guid.NewGuid().ToString("N");
        var paymentOptions = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(database).Options;
        var bookingOptions = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase(database).Options;
        var eventId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();

        await using (var booking = new BookingDbContext(bookingOptions))
        {
            booking.Holds.Add(new Hold
            {
                Id = holdId, ShowId = showId, ActorId = actorId, Status = HoldStatus.Converted,
                ExpiresAt = DateTime.UtcNow.AddMinutes(-5), CreatedAt = DateTime.UtcNow.AddMinutes(-20)
            });
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId, Status = OrderStatus.Paid,
                AmountMinor = 1000, Currency = "USD", ExpiresAt = DateTime.UtcNow.AddMinutes(-5),
                CreatedAt = DateTime.UtcNow.AddMinutes(-20), TicketSubtotalMinor = 1000,
                PlatformFeeMinor = 0, PlatformFeeRefundedMinor = 0, VatOnFeeMinor = 0,
                BuyerTotalMinor = 1000, FeeBearer = "Organizer", FeePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20"), FeePolicyVersion = 0
            }));
            await booking.SaveChangesAsync();
        }

        await using (var payments = new PaymentDbContext(paymentOptions))
        {
            payments.PaymentAttempts.Add(new PaymentAttempt
            {
                Id = attemptId, OrderId = orderId, ActorId = actorId, IdempotencyKey = "payment-key",
                Provider = "PayPal", ProviderReference = "PP-1", ProviderTransactionReference = "CAP-1",
                AmountMinor = 1000, Currency = "USD", Status = PaymentStatus.Paid,
                ExpiresAt = DateTime.UtcNow.AddMinutes(-5), CreatedAt = DateTime.UtcNow.AddMinutes(-20)
            });
            await payments.SaveChangesAsync();
        }

        var payload = JsonSerializer.Serialize(new EventCancelledIntegrationEvent(eventId, "Venue unavailable", DateTimeOffset.UtcNow));
        var message = new OutboxMessage(Guid.NewGuid(), "event", eventId.ToString(), CatalogEventTypes.EventCancelled,
            payload, DateTimeOffset.UtcNow, null, 0, DateTimeOffset.UtcNow, null, null);

        await using (var provider = BuildServices(database))
        await using (var scope = provider.CreateAsyncScope())
        {
            var consumer = new PaymentCancellationRefundConsumer(
                CatalogEventTypes.EventCancelled,
                scope.ServiceProvider.GetRequiredService<PaymentDbContext>(),
                scope.ServiceProvider.GetRequiredService<IBookingPaymentState>(),
                new FakeCatalogEventReader(showId), new PaymentReconciliationOptions(),
                NullLogger<PaymentCancellationRefundConsumer>.Instance,
                scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
            await consumer.HandleAsync(message, CancellationToken.None);
            await consumer.HandleAsync(message, CancellationToken.None);
        }

        await using var verify = new PaymentDbContext(paymentOptions);
        var exception = await verify.PaymentExceptions.SingleAsync();
        Assert.Equal(attemptId, exception.PaymentAttemptId);
        Assert.Equal(PaymentExceptionTypes.RefundPendingProviderConfirmation, exception.Type);
        Assert.Equal("event_cancelled:Venue unavailable", exception.Reason);
        Assert.Equal(PaymentRefundReason.OrganizerCancelled, exception.RefundReason);
        Assert.False(exception.RequiresManualReview);
        Assert.Equal(PaymentRefundReason.OrganizerCancelled, (await verify.PaymentAttempts.SingleAsync()).RefundReason);
        await using var verifyBooking = new BookingDbContext(bookingOptions);
        Assert.Equal(OrderStatus.RefundPending, (await verifyBooking.Orders.SingleAsync()).Status);
    }

    [Fact]
    public async Task EventCancelled_AfterPayoutConfirmation_CreatesManualReviewItem()
    {
        var database = Guid.NewGuid().ToString("N");
        var paymentOptions = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(database).Options;
        var bookingOptions = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase(database).Options;
        var eventId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        await using (var booking = new BookingDbContext(bookingOptions))
        {
            booking.Holds.Add(new Hold
            {
                Id = holdId, ShowId = showId, ActorId = actorId, Status = HoldStatus.Converted,
                ExpiresAt = now.AddMinutes(-5), CreatedAt = now.AddMinutes(-20)
            });
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId, Status = OrderStatus.Paid,
                AmountMinor = 1000, Currency = "USD", ExpiresAt = now.AddMinutes(-5),
                CreatedAt = now.AddMinutes(-20), TicketSubtotalMinor = 1000,
                PlatformFeeMinor = 0, PlatformFeeRefundedMinor = 0, VatOnFeeMinor = 0,
                BuyerTotalMinor = 1000, FeeBearer = "Organizer", FeePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20"), FeePolicyVersion = 0,
                OrganizerPayableMinor = 1000, PayoutStatus = PayoutStatus.PayoutConfirmed,
                PayoutReference = "payout-123", PayoutConfirmedBy = actorId, PayoutConfirmedAt = now
            }));
            await booking.SaveChangesAsync();
        }

        await using (var payments = new PaymentDbContext(paymentOptions))
        {
            payments.PaymentAttempts.Add(new PaymentAttempt
            {
                Id = attemptId, OrderId = orderId, ActorId = actorId, IdempotencyKey = "payment-key",
                Provider = "PayPal", ProviderReference = "PP-1", ProviderTransactionReference = "CAP-1",
                AmountMinor = 1000, Currency = "USD", Status = PaymentStatus.Paid,
                ExpiresAt = now.AddMinutes(-5), CreatedAt = now.AddMinutes(-20)
            });
            await payments.SaveChangesAsync();
        }

        var payload = JsonSerializer.Serialize(new EventCancelledIntegrationEvent(eventId, "Venue unavailable", DateTimeOffset.UtcNow));
        var message = new OutboxMessage(Guid.NewGuid(), "event", eventId.ToString(), CatalogEventTypes.EventCancelled,
            payload, DateTimeOffset.UtcNow, null, 0, DateTimeOffset.UtcNow, null, null);

        await using (var provider = BuildServices(database))
        await using (var scope = provider.CreateAsyncScope())
        {
            var consumer = new PaymentCancellationRefundConsumer(
                CatalogEventTypes.EventCancelled,
                scope.ServiceProvider.GetRequiredService<PaymentDbContext>(),
                scope.ServiceProvider.GetRequiredService<IBookingPaymentState>(),
                new FakeCatalogEventReader(showId), new PaymentReconciliationOptions(),
                NullLogger<PaymentCancellationRefundConsumer>.Instance,
                scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
            await consumer.HandleAsync(message, CancellationToken.None);
        }

        await using var verify = new PaymentDbContext(paymentOptions);
        var exception = await verify.PaymentExceptions.SingleAsync();
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.True(exception.RequiresManualReview);
        Assert.Equal("cancellation_refund_blocked_payout_confirmed", exception.ReconciliationNote);
        Assert.Equal(PaymentRefundReason.OrganizerCancelled, exception.RefundReason);
        var attempt = await verify.PaymentAttempts.SingleAsync();
        Assert.True(attempt.RequiresManualReview);
        Assert.Equal(PaymentRefundReason.OrganizerCancelled, attempt.RefundReason);

        await using var verifyBooking = new BookingDbContext(bookingOptions);
        var order = await verifyBooking.Orders.SingleAsync();
        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(PayoutStatus.PayoutConfirmed, order.PayoutStatus);
    }

    private sealed class FakeCatalogEventReader(Guid showId) : ICatalogEventReader
    {
        public Task<CatalogEventContextDto?> GetByEventAsync(Guid eventId, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogEventContextDto?>(null);

        public Task<CatalogEventContextDto?> GetByShowAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogEventContextDto?>(null);

        public Task<IReadOnlyList<Guid>> GetShowIdsByEventAsync(Guid eventId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>([showId]);

        public Task<IReadOnlyList<CatalogEventContextDto>> ListByOrganizationAsync(
            Guid organizationId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CatalogEventContextDto>>([]);
    }

    private static ServiceProvider BuildServices(string database)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        services.AddScoped(_ => new PaymentDbContext(new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(database).Options));
        services.AddScoped(_ => new BookingDbContext(new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase(database).Options));
        services.AddScoped<IBookingPaymentState, BookingPaymentState>();
        services.AddScoped<ICrossModuleUnitOfWork, CrossModuleUnitOfWork>();
        return services.BuildServiceProvider();
    }
}
