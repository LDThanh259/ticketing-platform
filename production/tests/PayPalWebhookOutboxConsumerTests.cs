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
        Assert.Equal("CAP-1", calls[0].ProviderTransactionReference);
        Assert.Equal(AmountMinor, calls[0].AmountMinor);
        Assert.Equal(Currency, calls[0].Currency);
        Assert.Equal("paypal_webhook", calls[0].Source);
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", calls[0].ProviderEventType);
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

    private static async Task HandleAsync(WorkHarness h, PayPalWebhookWorkItem work)
    {
        var message = CreateMessage(work);
        using var scope = h.Services.CreateAsyncScope();
        var consumer = new PayPalWebhookOutboxConsumer(
            new StaticScopeFactory(scope), NullLogger<PayPalWebhookOutboxConsumer>.Instance);
        await consumer.HandleAsync(message, CancellationToken.None);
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
