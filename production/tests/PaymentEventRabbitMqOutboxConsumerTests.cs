using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Ticketing;
using Ticketing.Ticketing.Application;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class PaymentEventRabbitMqOutboxConsumerTests
{
    [Fact]
    public void TicketingModule_RegistersDedicatedPublisherWithoutDirectIssuanceConsumer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTicketingModule(new ConfigurationBuilder().Build());

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(IOutboxMessageConsumer)
            && descriptor.ImplementationType == typeof(PaymentConfirmedOutboxPublisher));
        Assert.DoesNotContain(services, descriptor =>
            descriptor.ServiceType == typeof(IOutboxMessageConsumer)
            && descriptor.ImplementationType == typeof(PaymentConfirmedConsumer));
    }

    [Fact]
    public async Task TicketIssuancePublisher_UsesDedicatedQueueAndStableOutboxId()
    {
        var orderId = Guid.NewGuid();
        var rabbit = new RecordingRabbitPublisher(true);
        var options = Options.Create(new TicketIssuanceRabbitOptions { Queue = "ticketing.test-issuance" });
        var publisher = new PaymentConfirmedOutboxPublisher(
            rabbit, options, NullLogger<PaymentConfirmedOutboxPublisher>.Instance);
        var message = CreateMessage("payment.confirmed", JsonSerializer.Serialize(new { orderId }));

        await publisher.HandleAsync(message, CancellationToken.None);

        var sent = Assert.Single(rabbit.Messages);
        Assert.Equal("ticketing.test-issuance", sent.Queue);
        Assert.Equal(message.Id.ToString("N"), sent.BrokerMessageId);
        var envelope = Assert.IsType<TicketIssuanceEnvelope>(sent.Message);
        Assert.Equal(message.Id.ToString("N"), envelope.MessageId);
        Assert.Equal("payment.confirmed", envelope.EventType);
        Assert.Equal(1, envelope.SchemaVersion);
        Assert.Equal(message.OccurredAt, envelope.OccurredAt);
        Assert.Equal(message.AggregateId, envelope.AggregateId);
        Assert.Equal(orderId, envelope.OrderId);
        Assert.Equal(orderId, envelope.Payload.GetProperty("orderId").GetGuid());
    }

    [Fact]
    public async Task TicketIssuancePublisher_RabbitFailureLeavesOutboxConsumerUnprocessed()
    {
        var rabbit = new RecordingRabbitPublisher(false);
        var publisher = new PaymentConfirmedOutboxPublisher(
            rabbit, Options.Create(new TicketIssuanceRabbitOptions()),
            NullLogger<PaymentConfirmedOutboxPublisher>.Instance);
        var message = CreateMessage("payment.confirmed", JsonSerializer.Serialize(new { orderId = Guid.NewGuid() }));

        await Assert.ThrowsAsync<IOException>(() => publisher.HandleAsync(message, CancellationToken.None));

        Assert.Single(rabbit.Messages);
        Assert.Equal(message.Id.ToString("N"), rabbit.Messages[0].BrokerMessageId);
    }

    [Fact]
    public async Task TicketIssuancePublisher_InvalidPayloadIsPermanentAndDoesNotPublish()
    {
        var rabbit = new RecordingRabbitPublisher(true);
        var publisher = new PaymentConfirmedOutboxPublisher(
            rabbit, Options.Create(new TicketIssuanceRabbitOptions()),
            NullLogger<PaymentConfirmedOutboxPublisher>.Instance);
        var message = CreateMessage("payment.confirmed", "{\"orderId\":\"not-a-guid\"}");

        await Assert.ThrowsAsync<OutboxPermanentException>(() => publisher.HandleAsync(message, CancellationToken.None));

        Assert.Empty(rabbit.Messages);
    }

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
    public async Task RabbitFailure_RetriesDedicatedPublishWithStableMessageId()
    {
        var orderId = Guid.NewGuid();
        var message = CreateMessage("payment.confirmed", JsonSerializer.Serialize(new { orderId }));
        var inbox = new InMemoryInboxRepository();
        var rabbit = new RecordingRabbitPublisher(false, true);
        var services = new ServiceCollection();
        services.AddSingleton<IRabbitMqMessagePublisher>(rabbit);
        services.AddScoped<IOutboxMessageConsumer>(sp => new PaymentConfirmedOutboxPublisher(
            sp.GetRequiredService<IRabbitMqMessagePublisher>(),
            Options.Create(new TicketIssuanceRabbitOptions()),
            NullLogger<PaymentConfirmedOutboxPublisher>.Instance));
        using var provider = services.BuildServiceProvider();
        var publisher = new RoutingOutboxPublisher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        await Assert.ThrowsAsync<IOException>(
            () => publisher.PublishAsync(message, CancellationToken.None));

        Assert.False(await inbox.IsProcessedAsync(
            PaymentConfirmedOutboxPublisher.ConsumerNameValue, message.Id.ToString("n"), CancellationToken.None));

        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.True(await inbox.IsProcessedAsync(
            PaymentConfirmedOutboxPublisher.ConsumerNameValue, message.Id.ToString("n"), CancellationToken.None));
        Assert.Equal(2, rabbit.Messages.Count);
        Assert.All(rabbit.Messages, sent =>
        {
            Assert.Equal("ticketing.ticket-issuance", sent.Queue);
            Assert.Equal(message.Id.ToString("N"), sent.BrokerMessageId);
            Assert.Equal(orderId, Assert.IsType<TicketIssuanceEnvelope>(sent.Message).OrderId);
        });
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
