using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Infrastructure;

/// <summary>Queues one idempotent refund exception for every paid order affected by catalog cancellation.</summary>
public sealed class PaymentCancellationRefundConsumer : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public const string ConsumerName = "payment:catalog-cancellation-refund";
    private readonly PaymentDbContext _payments;
    private readonly BookingDbContext _booking;
    private readonly ICatalogEventReader _catalog;
    private readonly PaymentReconciliationOptions _options;
    private readonly ILogger<PaymentCancellationRefundConsumer> _logger;

    public PaymentCancellationRefundConsumer(
        string eventType,
        PaymentDbContext payments,
        BookingDbContext booking,
        ICatalogEventReader catalog,
        PaymentReconciliationOptions options,
        ILogger<PaymentCancellationRefundConsumer> logger)
    {
        EventType = eventType;
        _payments = payments;
        _booking = booking;
        _catalog = catalog;
        _options = options;
        _logger = logger;
    }

    public string EventType { get; }

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        Guid[] showIds;
        string reasonPrefix;
        string reason;
        if (message.EventType == CatalogEventTypes.EventCancelled)
        {
            var evt = JsonSerializer.Deserialize<EventCancelledIntegrationEvent>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("EventCancelled payload is empty.");
            showIds = (await _catalog.GetShowIdsByEventAsync(evt.EventId, ct)).ToArray();
            reasonPrefix = PaymentExceptionTypes.EventCancellationRefundReasonPrefix;
            reason = evt.Reason;
        }
        else if (message.EventType == CatalogEventTypes.ShowCancelled)
        {
            var evt = JsonSerializer.Deserialize<ShowCancelledIntegrationEvent>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("ShowCancelled payload is empty.");
            showIds = [evt.ShowId];
            reasonPrefix = PaymentExceptionTypes.ShowCancellationRefundReasonPrefix;
            reason = "Show cancelled";
        }
        else
        {
            throw new InvalidOperationException($"Unsupported cancellation event {message.EventType}.");
        }

        if (showIds.Length == 0) return;

        var paidOrderIds = await (
            from order in _booking.Orders.AsNoTracking()
            join hold in _booking.Holds.AsNoTracking() on order.HoldId equals hold.Id
            where order.Status == OrderStatus.Paid && showIds.Contains(hold.ShowId)
            select order.Id).ToListAsync(ct);
        if (paidOrderIds.Count == 0) return;

        var attempts = await _payments.PaymentAttempts
            .Where(attempt => paidOrderIds.Contains(attempt.OrderId) && attempt.Status == PaymentStatus.Paid)
            .ToListAsync(ct);

        foreach (var attempt in attempts)
        {
            var exception = await _payments.PaymentExceptions.SingleOrDefaultAsync(
                item => item.PaymentAttemptId == attempt.Id
                    && item.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation, ct);

            if (exception is null)
            {
                exception = new PaymentException
                {
                    Id = Guid.NewGuid(),
                    PaymentAttemptId = attempt.Id,
                    Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
                    IdempotencyKey = Guid.NewGuid().ToString("N"),
                    Reason = Truncate($"{reasonPrefix}{reason}"),
                    AmountMinor = attempt.AmountMinor,
                    ProviderReference = attempt.ProviderReference,
                    Status = PaymentExceptionStatus.Pending,
                    CreatedAt = DateTime.UtcNow
                };
                _payments.PaymentExceptions.Add(exception);
            }
            else if (exception.Status != PaymentExceptionStatus.Pending)
            {
                continue;
            }

            if (exception.ProviderRefundReference is null)
                exception.Reason = Truncate($"{reasonPrefix}{reason}");

            if (!_options.AutoRefundEventCancellation)
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "automatic_event_cancellation_refund_disabled";
            }
            else if (!string.Equals(attempt.Provider, "PayPal", StringComparison.OrdinalIgnoreCase))
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = $"refund_provider_not_supported:{attempt.Provider}";
            }
            else if (string.IsNullOrWhiteSpace(attempt.ProviderTransactionReference))
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "missing_provider_capture_reference";
            }

            var order = await _booking.Orders.SingleOrDefaultAsync(x => x.Id == attempt.OrderId, ct);
            if (order?.Status == OrderStatus.Paid)
                order.Status = OrderStatus.RefundPending;
        }

        await _booking.SaveChangesAsync(ct);
        await _payments.SaveChangesAsync(ct);
        _logger.LogInformation(
            "Cancellation {EventType} queued refunds for {Count} paid payment attempt(s); manual review required for unsupported providers or disabled automation.",
            message.EventType, attempts.Count);
    }

    private static string Truncate(string value) => value.Length <= 1000 ? value : value[..1000];
}
