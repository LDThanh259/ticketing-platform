using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Ticketing.Application;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// TICKETING-003 — hợp đồng của consumer <c>payment.refunded</c> với outbox (những phần
/// KHÔNG cần DB). Invariant DB (khoá order, tăng TokenVersion, idempotent) nằm ở
/// <see cref="TicketIssuancePostgresTests"/> trên PostgreSQL thật.
///
/// <para>Điểm quan trọng: consumer phải dùng đúng tên <c>ticketing:payment-refunded</c> để
/// inbox dedup không lẫn với consumer <c>payment.confirmed</c> — nếu trùng tên, một message
/// refund có thể bị coi là đã xử lý nhờ message confirm trước đó.</para>
/// </summary>
public sealed class PaymentRefundedConsumerTests
{
    [Fact]
    public async Task MalformedPayload_IsQuarantined_NotSwallowed()
    {
        var revoker = new RecordingRevoker();
        var consumer = new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance);

        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message("\"{ not json"), CancellationToken.None));
        Assert.Empty(revoker.Calls);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"orderId\":null}")]
    [InlineData("{\"orderId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public async Task PayloadWithoutUsableOrderId_IsQuarantined(string payload)
    {
        var revoker = new RecordingRevoker();
        var consumer = new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance);

        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message(payload), CancellationToken.None));
        Assert.Empty(revoker.Calls);
    }

    [Fact]
    public async Task ValidPayload_DelegatesToTheRevoker_WithThePaymentRefundedReason()
    {
        var revoker = new RecordingRevoker();
        var consumer = new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance);
        var orderId = Guid.NewGuid();

        await consumer.HandleAsync(
            Message(JsonSerializer.Serialize(new
            {
                attemptId = Guid.NewGuid(),
                orderId,
                amountMinor = 12500,
                currency = "VND",
                providerRefundReference = "ref-1"
            })),
            CancellationToken.None);

        var call = Assert.Single(revoker.Calls);
        Assert.Equal(orderId, call.OrderId);
        Assert.Equal(TicketRevoker.PaymentRefundedReason, call.Reason);
    }

    [Fact]
    public async Task ExtraCaptureRefunded_LeavesOrderTicketsActive()
    {
        var revoker = new RecordingRevoker();
        var consumer = new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance);

        await consumer.HandleAsync(
            Message(JsonSerializer.Serialize(new
            {
                orderId = Guid.NewGuid(),
                amountMinor = 12500,
                currency = "USD",
                orderRemainsPaid = true
            })),
            CancellationToken.None);

        Assert.Empty(revoker.Calls);
    }

    [Fact]
    public async Task RevokerFailure_Propagates_SoTheOutboxIsNotMarkedProcessed()
    {
        var revoker = new RecordingRevoker { Failure = new OutboxPermanentException("order does not exist") };
        var consumer = new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance);

        await Assert.ThrowsAsync<OutboxPermanentException>(
            () => consumer.HandleAsync(Message(ValidPayload()), CancellationToken.None));
    }

    [Fact]
    public void ConsumerName_DiffersFromTheIssuanceConsumer()
    {
        // Trùng tên ⇒ inbox chặn nhầm: message refund bị coi là đã xử lý.
        Assert.NotEqual(PaymentConfirmedConsumer.ConsumerName, PaymentRefundedConsumer.ConsumerName);
        Assert.Equal("ticketing:payment-refunded", PaymentRefundedConsumer.ConsumerName);
    }

    private static string ValidPayload() => JsonSerializer.Serialize(new { orderId = Guid.NewGuid() });

    private static OutboxMessage Message(string payloadJson) => new(
        Id: Guid.NewGuid(),
        AggregateType: "payment",
        AggregateId: Guid.NewGuid().ToString(),
        EventType: "payment.refunded",
        PayloadJson: payloadJson,
        OccurredAt: DateTimeOffset.UtcNow,
        PublishedAt: null,
        Attempts: 0,
        NextAttemptAt: DateTimeOffset.UtcNow,
        LeaseUntil: null,
        LastError: null);

    private sealed class RecordingRevoker : ITicketRevoker
    {
        public List<(Guid OrderId, string Reason)> Calls { get; } = [];
        public Exception? Failure { get; set; }

        public Task<TicketRevocationResult> RevokeOrderAsync(
            Guid orderId, string reason, CancellationToken ct, IReadOnlySet<Guid>? skipTicketIds = null)
        {
            Calls.Add((orderId, reason));
            return Failure is null
                ? Task.FromResult(new TicketRevocationResult(1, 0, 0))
                : Task.FromException<TicketRevocationResult>(Failure);
        }
    }
}
