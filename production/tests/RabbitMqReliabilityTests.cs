using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using RabbitMQ.Client.Events;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Notification.Workers;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class RabbitFactAttribute : FactAttribute
{
    public RabbitFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_RABBITMQ")))
            Skip = "Set TEST_RABBITMQ to an isolated local test broker.";
    }
}

public sealed class RabbitMqReliabilityTests
{
    [Fact]
    public void AuthenticationAndTopologyFailures_ArePermanent_ButTransportErrorsCanRetry()
    {
        Assert.True(RabbitMqFailure.IsPermanent(new BrokerUnreachableException(new AuthenticationFailureException("bad credentials"))));
        Assert.True(RabbitMqFailure.IsPermanent(new OperationInterruptedException(new ShutdownEventArgs(ShutdownInitiator.Peer, 406, "PRECONDITION_FAILED"))));
        Assert.False(RabbitMqFailure.IsPermanent(new IOException("connection reset")));
    }

    [Fact]
    public async Task Worker_RetriesUnavailableConnection_AndCancellationInterruptsBackoff()
    {
        var factory = new TestConnectionFactory(null);
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var worker = new GenericNotificationWorker(factory, provider, NullLogger<GenericNotificationWorker>.Instance);
        await worker.StartAsync(default);
        await WaitUntilAsync(() => factory.Attempts >= 2);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await worker.StopAsync(timeout.Token);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Worker_DoesNotRetryPermanentConfigurationFailures()
    {
        var factory = new TestConnectionFactory(null) { Error = new ArgumentException("invalid configuration") };
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var worker = new GenericNotificationWorker(factory, provider, NullLogger<GenericNotificationWorker>.Instance);
        await worker.StartAsync(default);
        await Assert.ThrowsAsync<ArgumentException>(() => worker.ExecuteTask!);
        Assert.Equal(1, factory.Attempts);
    }

    [RabbitFact]
    public async Task Worker_RecoversAfterInitialFailures_AndPublisherPreservesStableId()
    {
        await using var connection = await ConnectAsync();
        var proxy = DispatchProxy.Create<IConnection, ConnectionProxy>();
        var recorder = (ConnectionProxy)(object)proxy;
        recorder.Target = connection;
        var factory = new TestConnectionFactory(proxy) { FailuresBeforeSuccess = 1 };
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var worker = new GenericNotificationWorker(factory, provider, NullLogger<GenericNotificationWorker>.Instance);
        await worker.StartAsync(default);
        await WaitUntilAsync(() => factory.Attempts >= 2);
        await using var channel = await connection.CreateChannelAsync();
        await WaitUntilAsync(async () =>
        {
            var queue = await channel.QueueDeclarePassiveAsync(NotificationQueues.GenericRequest);
            return queue.ConsumerCount > 0;
        });
        var originalChannel = recorder.LastChannel!;
        // The worker can dispose the channel immediately on its shutdown event,
        // while the test's CloseAsync is still cleaning up the recovery record.
        try { await originalChannel.CloseAsync(); }
        catch (ObjectDisposedException) { }
        await WaitUntilAsync(() => factory.Attempts >= 3 && recorder.LastChannel != originalChannel);
        await WaitUntilAsync(async () => (await channel.QueueDeclarePassiveAsync(NotificationQueues.GenericRequest)).ConsumerCount > 0);
        var publisher = new RabbitMqMessagePublisher(factory, NullLogger<RabbitMqMessagePublisher>.Instance);
        var name = "reliability-test-" + Guid.NewGuid().ToString("n");
        try
        {
            Assert.True(await publisher.PublishAsync(name, "stable-message-id", new { ok = true }));
            var message = await channel.BasicGetAsync(name, autoAck: true);
            Assert.NotNull(message);
            Assert.Equal("stable-message-id", message.BasicProperties.MessageId);
            Assert.True(message.BasicProperties.Persistent);
            Assert.True(message.BasicProperties.Timestamp.UnixTime > 0);
        }
        finally
        {
            await worker.StopAsync(default);
            await channel.QueueDeleteAsync(name);
        }
    }

    [RabbitFact]
    public async Task UnroutablePublish_LeavesOutboxPending_AndInboxUnprocessed()
    {
        await using var connection = await ConnectAsync();
        await using var admin = await connection.CreateChannelAsync();
        var queue = "unroutable-test-" + Guid.NewGuid().ToString("n");
        // Delete after declaration but before publish: exercise a real basic.return and
        // the v7 client's confirmation tracking, rather than a fake publisher failure.
        var proxy = DispatchProxy.Create<IConnection, ConnectionProxy>();
        ((ConnectionProxy)(object)proxy).Target = connection;
        ((ConnectionProxy)(object)proxy).BeforePublish = () => admin.QueueDeleteAsync(queue).GetAwaiter().GetResult();
        var publisher = new RabbitMqMessagePublisher(new TestConnectionFactory(proxy), NullLogger<RabbitMqMessagePublisher>.Instance);
        var repository = new InMemoryOutboxRepository();
        var inbox = new InMemoryInboxRepository();
        var consumer = new QueueConsumer(publisher, queue);
        using var services = new ServiceCollection()
            .AddSingleton<IOutboxMessageConsumer>(consumer)
            .BuildServiceProvider();
        var routing = new RoutingOutboxPublisher(services.GetRequiredService<IServiceScopeFactory>(), inbox, NullLogger<RoutingOutboxPublisher>.Instance);
        var config = new ConfigurationBuilder().Build();
        using var worker = new OutboxWorker(config, repository, routing, NullLogger<OutboxWorker>.Instance);
        await repository.WriteAsync("test", "one", "test.rabbit", new { });
        await worker.RunOnceAsync(default);
        Assert.Equal(1, await repository.GetBacklogCountAsync());
        Assert.NotEqual(Guid.Empty, consumer.MessageId);
        Assert.False(await inbox.IsProcessedAsync("test-rabbit", consumer.MessageId.ToString("n")));
        Assert.Empty(await repository.ClaimPendingAsync(1)); // scheduled for retry, not immediately reclaimable
    }

    private sealed class QueueConsumer(IRabbitMqMessagePublisher publisher, string queue) : IOutboxMessageConsumer
    {
        public string EventType => "test.rabbit";
        public string ConsumerName => "test-rabbit";
        public Guid MessageId { get; private set; }
        public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
        {
            MessageId = message.Id;
            if (!await publisher.PublishAsync(queue, message.Id.ToString("n"), new { }, ct))
                throw new IOException("Broker did not confirm a routed message.");
        }
    }

    private sealed class TestConnectionFactory(IConnection? connection) : IRabbitMqConnectionFactory
    {
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);
        public int FailuresBeforeSuccess { get; init; }
        public Exception? Error { get; init; }
        public IConnection? GetConnection()
        {
            var attempt = Interlocked.Increment(ref _attempts);
            if (Error is not null) throw Error;
            return attempt <= FailuresBeforeSuccess ? null : connection;
        }
    }

    public class ConnectionProxy : DispatchProxy
    {
        public IConnection Target = null!;
        public Action BeforePublish = () => { };
        public IChannel? LastChannel;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method!.Name == nameof(IConnection.CreateChannelAsync)
                ? WrapAsync((Task<IChannel>)method.Invoke(Target, args)!) : method.Invoke(Target, args);
        private async Task<IChannel> WrapAsync(Task<IChannel> pending)
        {
            var channel = DispatchProxy.Create<IChannel, ChannelProxy>();
            ((ChannelProxy)(object)channel).Target = LastChannel = await pending;
            ((ChannelProxy)(object)channel).BeforePublish = BeforePublish;
            return channel;
        }
    }

    public class ChannelProxy : DispatchProxy
    {
        public IChannel Target = null!;
        public Action BeforePublish = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IChannel.BasicPublishAsync)) BeforePublish();
            return method.Invoke(Target, args);
        }
    }

    private static Task<IConnection> ConnectAsync() => new ConnectionFactory
        { Uri = new Uri(Environment.GetEnvironmentVariable("TEST_RABBITMQ")!) }.CreateConnectionAsync();

    private static Task WaitUntilAsync(Func<bool> predicate) => WaitUntilAsync(() => Task.FromResult(predicate()));
    private static async Task WaitUntilAsync(Func<Task<bool>> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!await predicate()) await Task.Delay(50, timeout.Token);
    }
}
