using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment.Application;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Worker consumer cho outbox event `payment.paypal_webhook_received`.
/// Endpoint webhook chỉ validate + xác minh + enqueue; consumer là nơi xử lý nghiệp vụ.
/// </summary>
public sealed class PayPalWebhookOutboxConsumerTests
{
    private const string Currency = "VND";
    private const long AmountMinor = 12500;

    [Fact]
    public async Task CaptureCompleted_WorkerForwardsVerifiedMoneyToSettlement()
    {
        var h = await BuildHarnessAsync();
        var work = new PayPalWebhookWorkItem(
            "WH-1", "PAYMENT.CAPTURE.COMPLETED", $"PP-ORDER-{h.AttemptId:N}", "CAP-1",
            PaymentProviderStatus.Succeeded, AmountMinor, Currency);
        await HandleAsync(h, work);

        var calls = h.Settlement.PaymentCalls;
        Assert.Single(calls);
        Assert.Equal(h.AttemptId, calls[0].AttemptId);
        Assert.Equal($"PP-ORDER-{h.AttemptId:N}", calls[0].ProviderReference);
        Assert.Null(calls[0].ProviderEventKey);   // ingress đã ghi payment_provider_events
        Assert.Equal("paypal:WH-1", calls[0].RecordedProviderEventKey);
        Assert.Equal("CAP-1", calls[0].ProviderTransactionReference);
        Assert.Equal(AmountMinor, calls[0].AmountMinor);
        Assert.Equal(Currency, calls[0].Currency);
        Assert.Equal("paypal_webhook", calls[0].Source);
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", calls[0].ProviderEventType);
        await using var scope = h.Services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().ProviderEvents.SingleAsync();
        Assert.Equal(h.AttemptId, saved.PaymentAttemptId);
    }

    [Fact]
    public async Task CaptureCompleted_AmountMismatch_ThrowsOutboxPermanentException()
    {
        var h = await BuildHarnessAsync();
        h.Settlement.PaymentOutcome = PaymentSettlementOutcome.AmountMismatch;
        var work = new PayPalWebhookWorkItem(
            "WH-2", "PAYMENT.CAPTURE.COMPLETED", $"PP-ORDER-{h.AttemptId:N}", "CAP-2",
            PaymentProviderStatus.Succeeded, 999, Currency);
        await Assert.ThrowsAsync<OutboxPermanentException>(() => HandleAsync(h, work));
        Assert.Equal("paypal:WH-2", Assert.Single(h.Settlement.PaymentCalls).RecordedProviderEventKey);
    }

    [Fact]
    public async Task CaptureCompleted_InventoryUnavailable_ThrowsIOExceptionForRetry()
    {
        var h = await BuildHarnessAsync();
        h.Settlement.PaymentOutcome = PaymentSettlementOutcome.InventoryUnavailable;
        var work = new PayPalWebhookWorkItem(
            "WH-3", "PAYMENT.CAPTURE.COMPLETED", $"PP-ORDER-{h.AttemptId:N}", "CAP-3",
            PaymentProviderStatus.Succeeded, AmountMinor, Currency);
        await Assert.ThrowsAsync<IOException>(() => HandleAsync(h, work));
    }

    [Fact]
    public async Task UnmatchedAttempt_PersistsProviderEventWithoutSettlement()
    {
        var h = await BuildHarnessAsync();
        var work = new PayPalWebhookWorkItem(
            "WH-4", "PAYMENT.CAPTURE.COMPLETED", "PP-ORDER-UNKNOWN", "CAP-4",
            PaymentProviderStatus.Succeeded, AmountMinor, Currency);
        await HandleAsync(h, work);

        Assert.Empty(h.Settlement.PaymentCalls);
        using var scope = h.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var saved = await db.ProviderEvents.AsNoTracking().SingleAsync();
        Assert.Equal("paypal:WH-4", saved.ProviderEventKey);
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", saved.EventType);
    }

    [Fact]
    public async Task ReviewEvent_Denied_CreatesManualReviewExceptionAndAttachesAttempt()
    {
        var h = await BuildHarnessAsync();
        var work = new PayPalWebhookWorkItem(
            "WH-5", "PAYMENT.CAPTURE.DENIED", $"PP-ORDER-{h.AttemptId:N}", "CAP-DENIED",
            PaymentProviderStatus.Failed, AmountMinor, Currency);
        await HandleAsync(h, work);

        Assert.Empty(h.Settlement.PaymentCalls);
        using var scope = h.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.AsNoTracking().SingleAsync();
        Assert.True(attempt.RequiresManualReview);
        var exception = await db.PaymentExceptions.SingleAsync();
        Assert.Equal(PaymentExceptionTypes.PaymentRequiresManualReview, exception.Type);
        var saved = await db.ProviderEvents.AsNoTracking().SingleAsync();
        Assert.Equal(h.AttemptId, saved.PaymentAttemptId);
    }

    [Fact]
    public async Task ApprovedOrder_CapturesQueriesThenSettles()
    {
        var h = await BuildHarnessAsync();
        var provider = (ScriptedPaymentProvider)h.Provider;
        provider.CaptureFailure = null;
        provider.CaptureResult = new PaymentProviderCaptureResult("CAP-1", PaymentProviderStatus.Succeeded, "{}");
        provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{h.AttemptId:N}", PaymentProviderStatus.Succeeded, "CAP-1", null, "{}", AmountMinor, Currency);
        var work = new PayPalWebhookWorkItem(
            "WH-6", "CHECKOUT.ORDER.APPROVED", $"PP-ORDER-{h.AttemptId:N}", null,
            PaymentProviderStatus.Pending, null, null);
        await HandleAsync(h, work);

        Assert.Equal(1, provider.CaptureCalls);
        Assert.Equal(1, provider.PaymentQueryCalls);
        var calls = h.Settlement.PaymentCalls;
        Assert.Single(calls);
        Assert.Equal(h.AttemptId, calls[0].AttemptId);
        Assert.Equal("paypal_approved_webhook_capture", calls[0].Source);
        Assert.Equal("paypal:WH-6", calls[0].RecordedProviderEventKey);
        await using var scope = h.Services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().ProviderEvents.SingleAsync();
        Assert.Equal(h.AttemptId, saved.PaymentAttemptId);
    }

    [Fact]
    public async Task ApprovedOrder_WithCaptureTimeout_ParksAttemptForReconciliation()
    {
        var h = await BuildHarnessAsync();
        var provider = (ScriptedPaymentProvider)h.Provider;
        provider.CaptureFailure = new TimeoutException("simulated capture timeout");
        var work = new PayPalWebhookWorkItem(
            "WH-7", "CHECKOUT.ORDER.APPROVED", $"PP-ORDER-{h.AttemptId:N}", null,
            PaymentProviderStatus.Pending, null, null);
        await HandleAsync(h, work);

        Assert.Empty(h.Settlement.PaymentCalls);
        using var scope = h.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.AsNoTracking().SingleAsync();
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
    }

    [Fact]
    public async Task InvalidPayload_ThrowsOutboxPermanentException()
    {
        var h = await BuildHarnessAsync();
        var message = new OutboxMessage(Guid.NewGuid(), "payment", "agg", PayPalWebhookOutboxConsumer.EventTypeName,
            "not-json", DateTimeOffset.UtcNow, null, 0, DateTimeOffset.UtcNow, null, null);
        using var scope = h.Services.CreateAsyncScope();
        var consumer = new PayPalWebhookOutboxConsumer(
            new StaticScopeFactory(scope), NullLogger<PayPalWebhookOutboxConsumer>.Instance);
        await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(message, CancellationToken.None));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(248)]
    public async Task CaptureCompleted_AcceptsEventIdsUpToStorageLimit(int length)
    {
        var h = await BuildHarnessAsync();
        var work = new PayPalWebhookWorkItem(new string('W', length), "PAYMENT.CAPTURE.COMPLETED",
            $"PP-ORDER-{h.AttemptId:N}", "CAP-1", PaymentProviderStatus.Succeeded, AmountMinor, Currency);
        await HandleAsync(h, work);
        Assert.Single(h.Settlement.PaymentCalls);
    }

    [Theory]
    [InlineData(249)]
    [InlineData(255)]
    public async Task OversizedEventId_IsRejected(int length)
    {
        var h = await BuildHarnessAsync();
        var work = new PayPalWebhookWorkItem(new string('W', length), "PAYMENT.CAPTURE.COMPLETED",
            $"PP-ORDER-{h.AttemptId:N}", "CAP-1", PaymentProviderStatus.Succeeded, AmountMinor, Currency);
        var consumer = new PayPalWebhookOutboxConsumer(
            h.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PayPalWebhookOutboxConsumer>.Instance);
        await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(CreateMessage(work), default));
        Assert.Empty(h.Settlement.PaymentCalls);
    }

    [Theory]
    [InlineData("PAYMENT.CAPTURE.COMPLETED")]
    [InlineData("PAYMENT.CAPTURE.REVERSED")]
    public async Task KnownCaptureWithoutOrderReference_IsCorrelated(string eventType)
    {
        var h = await BuildHarnessAsync();
        await using (var scope = h.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            (await db.PaymentAttempts.SingleAsync()).ProviderTransactionReference = "CAP-1";
            await db.SaveChangesAsync();
        }
        var work = new PayPalWebhookWorkItem("WH-CAPTURE-ONLY", eventType, "", "CAP-1",
            PaymentProviderStatus.Succeeded, AmountMinor, Currency);
        await HandleAsync(h, work);
        await using var read = h.Services.CreateAsyncScope();
        var saved = read.ServiceProvider.GetRequiredService<PaymentDbContext>();
        Assert.Equal(h.AttemptId, (await saved.ProviderEvents.SingleAsync()).PaymentAttemptId);
        if (eventType == "PAYMENT.CAPTURE.COMPLETED")
            Assert.Equal($"PP-ORDER-{h.AttemptId:N}", Assert.Single(h.Settlement.PaymentCalls).ProviderReference);
        else
            Assert.Equal(PaymentExceptionTypes.ProviderReversedOrRefundedExternally,
                (await saved.PaymentExceptions.SingleAsync()).Type);
    }

    [Fact]
    public async Task ApprovedOrder_AlreadyPaid_StillAttachesProviderEvent()
    {
        var h = await BuildHarnessAsync();
        await using (var scope = h.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            (await db.PaymentAttempts.SingleAsync()).Status = PaymentStatus.Paid;
            await db.SaveChangesAsync();
        }
        await HandleAsync(h, new PayPalWebhookWorkItem("WH-PAID", "CHECKOUT.ORDER.APPROVED",
            $"PP-ORDER-{h.AttemptId:N}", null, PaymentProviderStatus.Pending, null, null));
        Assert.Equal(0, ((ScriptedPaymentProvider)h.Provider).CaptureCalls);
        await using var read = h.Services.CreateAsyncScope();
        Assert.Equal(h.AttemptId, (await read.ServiceProvider.GetRequiredService<PaymentDbContext>()
            .ProviderEvents.SingleAsync()).PaymentAttemptId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApprovedOrder_CancelledDuringProviderCall_DurablyHandsOffWithoutRecapture(bool duringQuery)
    {
        var h = await BuildHarnessAsync();
        var provider = (ScriptedPaymentProvider)h.Provider;
        using var cancellation = new CancellationTokenSource();
        if (duringQuery)
        {
            provider.CaptureFailure = null;
            provider.BeforePaymentQuery = cancellation.Cancel;
            provider.PaymentQueryFailure = new OperationCanceledException(cancellation.Token);
        }
        else
        {
            provider.BeforeCapture = cancellation.Cancel;
            provider.CaptureFailure = new OperationCanceledException(cancellation.Token);
        }
        var work = new PayPalWebhookWorkItem("WH-CANCELLED", "CHECKOUT.ORDER.APPROVED",
            $"PP-ORDER-{h.AttemptId:N}", null, PaymentProviderStatus.Pending, null, null);
        await HandleAsync(h, work, cancellation.Token);
        Assert.True(cancellation.IsCancellationRequested);
        await using (var read = h.Services.CreateAsyncScope())
        {
            var db = read.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var attempt = await db.PaymentAttempts.SingleAsync();
            Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
            Assert.NotNull(attempt.NextReconciliationAt);
            Assert.Equal(h.AttemptId, (await db.ProviderEvents.SingleAsync()).PaymentAttemptId);
        }
        await HandleAsync(h, work);
        Assert.Equal(1, provider.CaptureCalls);
        Assert.Empty(h.Settlement.PaymentCalls);
    }

    private static async Task HandleAsync(WorkHarness h, PayPalWebhookWorkItem work, CancellationToken ct = default)
    {
        // Reproduce ingress: the provider event exists before its outbox delivery.
        await using (var scope = h.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var key = PayPalWebhookWorkItem.ProviderEventKeyPrefix + work.ProviderEventKey;
            if (!await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == key))
            {
                db.ProviderEvents.Add(new PaymentProviderEvent
                {
                    Id = Guid.NewGuid(), ProviderEventKey = key, ProviderReference = work.ProviderReference,
                    EventType = work.EventType, CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }
        }
        var message = CreateMessage(work);
        var consumer = new PayPalWebhookOutboxConsumer(
            h.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PayPalWebhookOutboxConsumer>.Instance);
        await consumer.HandleAsync(message, ct);
    }

    private sealed class StaticScopeFactory(IServiceScope scope) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => scope;
    }

    private static OutboxMessage CreateMessage(PayPalWebhookWorkItem work) => new(
        Guid.NewGuid(), "payment", work.ProviderEventKey, PayPalWebhookOutboxConsumer.EventTypeName,
        JsonSerializer.Serialize(work), DateTimeOffset.UtcNow, null, 0,
        DateTimeOffset.UtcNow, null, null);

    private sealed record WorkHarness(
        ServiceProvider Services, IPaymentProvider Provider,
        FakeSettlementService Settlement, Guid AttemptId);

    private static async Task<WorkHarness> BuildHarnessAsync()
    {
        var database = Guid.NewGuid().ToString("N");
        var provider = new ScriptedPaymentProvider();
        var settlement = new FakeSettlementService();
        var services = new ServiceCollection();
        services.AddSingleton<IPaymentProvider>(provider);
        services.AddSingleton<IPaymentSettlementService>(settlement);
        services.AddDbContext<PaymentDbContext>(options => options.UseInMemoryDatabase(database));
        var sp = services.BuildServiceProvider();
        Guid attemptId;
        using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            attemptId = Guid.NewGuid();
            db.PaymentAttempts.Add(new PaymentAttempt
            {
                Id = attemptId, OrderId = Guid.NewGuid(), ActorId = Guid.NewGuid(),
                IdempotencyKey = $"key-{attemptId:N}", Provider = "PayPal",
                ProviderReference = $"PP-ORDER-{attemptId:N}",
                AmountMinor = AmountMinor, Currency = Currency,
                Status = PaymentStatus.Pending,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        return new WorkHarness(sp, provider, settlement, attemptId);
    }
}
