using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Ticketing.Application;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class PaymentEventRabbitMqOutboxConsumerTests
{
    [Theory]
    [InlineData(PaymentEventOutboxConsumer.PaymentConfirmed)]
    [InlineData(PaymentEventOutboxConsumer.PaymentRefunded)]
    [InlineData(PaymentEventOutboxConsumer.PaymentLateSuccessRefundPending)]
    public async Task Publish_UsesDurableQueueAndStructuredEnvelopeWithStableOutboxId(string eventType)
    {
        var rabbit = new RecordingRabbitPublisher(true);
        var message = CreateMessage(eventType);
        var consumer = new PaymentEventOutboxConsumer(rabbit, eventType);

        await consumer.HandleAsync(message, CancellationToken.None);

        var published = Assert.Single(rabbit.Messages);
        Assert.Equal(PaymentEventOutboxConsumer.QueueName, published.Queue);
        Assert.Equal(message.Id.ToString("N"), published.BrokerMessageId);
        var envelope = Assert.IsType<PaymentEventEnvelope>(published.Message);
        Assert.Equal(message.Id.ToString("N"), envelope.MessageId);
        Assert.Equal(eventType, envelope.EventType);
        Assert.Equal("payment", envelope.AggregateType);
        Assert.Equal(message.AggregateId, envelope.AggregateId);
        Assert.Equal("orderId", Assert.Single(envelope.Data.EnumerateObject()).Name);
    }

    [Fact]
    public async Task RabbitFailure_RetriesWithoutRepeatingTicketIssuance()
    {
        var orderId = Guid.NewGuid();
        var message = CreateMessage("payment.confirmed", JsonSerializer.Serialize(new { orderId }));
        var inbox = new InMemoryInboxRepository();
        var rabbit = new RecordingRabbitPublisher(false, true);
        var issuer = new RecordingIssuer();
        var services = new ServiceCollection();
        services.AddSingleton<IRabbitMqMessagePublisher>(rabbit);
        services.AddSingleton<IOutboxMessageConsumer>(
            new PaymentConfirmedConsumer(issuer, NullLogger<PaymentConfirmedConsumer>.Instance));
        services.AddScoped<IOutboxMessageConsumer>(sp => new PaymentEventOutboxConsumer(
            sp.GetRequiredService<IRabbitMqMessagePublisher>(), "payment.confirmed"));
        using var provider = services.BuildServiceProvider();
        var publisher = new RoutingOutboxPublisher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(message, CancellationToken.None));

        Assert.Single(issuer.Calls);
        Assert.True(await inbox.IsProcessedAsync(
            PaymentConfirmedConsumer.ConsumerName, message.Id.ToString("n"), CancellationToken.None));
        Assert.False(await inbox.IsProcessedAsync(
            PaymentEventOutboxConsumer.ConsumerName, message.Id.ToString("n"), CancellationToken.None));

        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.Single(issuer.Calls);
        Assert.True(await inbox.IsProcessedAsync(
            PaymentEventOutboxConsumer.ConsumerName, message.Id.ToString("n"), CancellationToken.None));
        Assert.Equal(2, rabbit.Messages.Count);
        Assert.Equal(message.Id.ToString("N"), rabbit.Messages[0].BrokerMessageId);
        Assert.Equal(rabbit.Messages[0].BrokerMessageId, rabbit.Messages[1].BrokerMessageId);
        Assert.Equal(
            JsonSerializer.Serialize(rabbit.Messages[0].Message),
            JsonSerializer.Serialize(rabbit.Messages[1].Message));
    }

    [Fact]
    public async Task RabbitFailure_RetriesWithoutRepeatingTicketRevocation()
    {
        var revoker = new RecordingRevoker();
        var message = CreateMessage("payment.refunded", JsonSerializer.Serialize(new { orderId = Guid.NewGuid() }));
        var rabbit = new RecordingRabbitPublisher(false, true);
        var inbox = new InMemoryInboxRepository();
        var services = new ServiceCollection();
        services.AddSingleton<IRabbitMqMessagePublisher>(rabbit);
        services.AddSingleton<IOutboxMessageConsumer>(
            new PaymentRefundedConsumer(revoker, NullLogger<PaymentRefundedConsumer>.Instance));
        services.AddScoped<IOutboxMessageConsumer>(sp => new PaymentEventOutboxConsumer(
            sp.GetRequiredService<IRabbitMqMessagePublisher>(), "payment.refunded"));
        using var provider = services.BuildServiceProvider();
        var publisher = new RoutingOutboxPublisher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(message, CancellationToken.None));
        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.Single(revoker.Calls);
        Assert.Equal(2, rabbit.Messages.Count);
    }

    private static OutboxMessage CreateMessage(string eventType, string? payload = null) => new(
        Id: Guid.NewGuid(),
        AggregateType: "payment",
        AggregateId: Guid.NewGuid().ToString("N"),
        EventType: eventType,
        PayloadJson: payload ?? "{\"orderId\":\"order-1\"}",
        OccurredAt: DateTimeOffset.UtcNow,
        PublishedAt: null,
        Attempts: 0,
        NextAttemptAt: DateTimeOffset.UtcNow,
        LeaseUntil: null,
        LastError: null);

    private sealed class RecordingRabbitPublisher(params bool[] results) : IRabbitMqMessagePublisher
    {
        public List<(string Queue, string BrokerMessageId, object Message)> Messages { get; } = [];
        private int _calls;

        public Task<bool> PublishAsync<T>(string queueName, T message, CancellationToken cancellationToken = default)
            => RecordAsync(queueName, Guid.NewGuid().ToString("N"), message);

        public Task<bool> PublishAsync<T>(
            string queueName,
            string messageId,
            T message,
            CancellationToken cancellationToken = default)
            => RecordAsync(queueName, messageId, message);

        private Task<bool> RecordAsync<T>(string queue, string messageId, T message)
        {
            Messages.Add((queue, messageId, message!));
            return Task.FromResult(results[_calls++]);
        }
    }

    private sealed class RecordingIssuer : ITicketIssuer
    {
        public List<Guid> Calls { get; } = [];

        public Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct)
        {
            Calls.Add(orderId);
            return Task.FromResult(new TicketIssuanceResult(1, 0));
        }
    }

    private sealed class RecordingRevoker : ITicketRevoker
    {
        public List<Guid> Calls { get; } = [];

        public Task<TicketRevocationResult> RevokeOrderAsync(
            Guid orderId,
            string reason,
            CancellationToken ct,
            IReadOnlySet<Guid>? skipTicketIds = null)
        {
            Calls.Add(orderId);
            return Task.FromResult(new TicketRevocationResult(1, 0, 0));
        }
    }
}
