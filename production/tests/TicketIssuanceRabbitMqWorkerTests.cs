using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Persistence;
using Ticketing.Ticketing.Workers;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class RabbitAndPostgresFactAttribute : FactAttribute
{
    public RabbitAndPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_RABBITMQ"))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_POSTGRES")))
        {
            Skip = "Set TEST_RABBITMQ and TEST_POSTGRES to isolated local services.";
            return;
        }

        if (!TicketPostgresFixture.ProbeAvailable())
            Skip = "TEST_POSTGRES is not reachable.";
    }
}

[Collection(TicketingPostgresCollection.Name)]
public sealed class TicketIssuanceRabbitMqWorkerTests(TicketPostgresFixture fixture)
    : IClassFixture<TicketPostgresFixture>
{
    [RabbitAndPostgresFact]
    public async Task Worker_AcksOnlyAfterIssuerReturnsAndUsesDedicatedInboxIdentity()
    {
        var issuer = new RecordingTicketIssuer(blockUntilReleased: true);
        await using var running = await StartWorkerAsync(issuer);
        var messageId = Guid.NewGuid();
        await PublishAsync(running.Admin, running.Options.Queue, CreateEnvelope(messageId, Guid.NewGuid()));

        await issuer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Single(issuer.Calls);
        await PublishAsync(running.Admin, running.Options.Queue,
            CreateEnvelope(Guid.NewGuid(), Guid.NewGuid()));
        await Task.Delay(200);
        Assert.Single(issuer.Calls);
        Assert.Equal(1u, (await running.Admin.QueueDeclarePassiveAsync(running.Options.Queue)).MessageCount);

        issuer.Release.TrySetResult(true);
        await WaitUntilAsync(async () =>
            issuer.Calls.Count == 2
            && (await running.Admin.QueueDeclarePassiveAsync(running.Options.Queue)).MessageCount == 0);

        var call = issuer.Calls.First(item => item.MessageId == messageId);
        Assert.Equal(PaymentConfirmedRabbitMqWorker.ConsumerName, call.Consumer);
        Assert.Equal(messageId, call.MessageId);
    }

    [RabbitAndPostgresFact]
    public async Task Worker_ShutdownLeavesAnUncommittedDeliveryForRedelivery()
    {
        var issuer = new RecordingTicketIssuer(blockUntilReleased: true);
        await using var running = await StartWorkerAsync(issuer);
        await PublishAsync(running.Admin, running.Options.Queue,
            CreateEnvelope(Guid.NewGuid(), Guid.NewGuid()));
        await issuer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await running.StopWorkerAsync();

        // Closing the channel completes on the client before the broker has
        // requeued the unacked delivery, so poll instead of asserting once.
        await WaitUntilAsync(async () =>
        {
            var queue = await running.Admin.QueueDeclarePassiveAsync(running.Options.Queue);
            return queue.MessageCount == 1 && queue.ConsumerCount == 0;
        });
    }

    [RabbitAndPostgresFact]
    public async Task Worker_RetriesTransientFailureThenRoutesToDlq()
    {
        var issuer = new RecordingTicketIssuer(failure: new IOException("temporary database failure"));
        await using var running = await StartWorkerAsync(issuer, maxRetries: 1);
        await PublishAsync(running.Admin, running.Options.Queue,
            CreateEnvelope(Guid.NewGuid(), Guid.NewGuid()));

        await WaitUntilAsync(async () =>
            (await running.Admin.QueueDeclarePassiveAsync(running.Options.DeadLetterQueue)).MessageCount == 1);

        Assert.Equal(2, issuer.Calls.Count);
        Assert.Equal(0u, (await running.Admin.QueueDeclarePassiveAsync(running.Options.Queue)).MessageCount);
        Assert.Equal(0u, (await running.Admin.QueueDeclarePassiveAsync(running.Options.RetryQueue)).MessageCount);
    }

    [RabbitAndPostgresFact]
    public async Task Worker_RoutesInvalidEnvelopeToDlqWithoutCallingIssuer()
    {
        var issuer = new RecordingTicketIssuer();
        await using var running = await StartWorkerAsync(issuer);
        await PublishAsync(running.Admin, running.Options.Queue,
            CreateEnvelope(Guid.NewGuid(), Guid.NewGuid()) with { SchemaVersion = 2 });

        await WaitUntilAsync(async () =>
            (await running.Admin.QueueDeclarePassiveAsync(running.Options.DeadLetterQueue)).MessageCount == 1);

        Assert.Empty(issuer.Calls);
    }

    private async Task<RunningWorker> StartWorkerAsync(
        RecordingTicketIssuer issuer, int maxRetries = 1)
    {
        await fixture.InitializeAsync();
        var connection = await new ConnectionFactory
        {
            Uri = new Uri(Environment.GetEnvironmentVariable("TEST_RABBITMQ")!),
            ConsumerDispatchConcurrency = 2
        }.CreateConnectionAsync();
        var admin = await connection.CreateChannelAsync();
        var suffix = Guid.NewGuid().ToString("n");
        var options = new TicketIssuanceRabbitOptions
        {
            Queue = $"ticket-issuance-test-{suffix}",
            RetryQueue = $"ticket-issuance-test-{suffix}.retry",
            DeadLetterQueue = $"ticket-issuance-test-{suffix}.dlq",
            Prefetch = 1,
            Concurrency = 1,
            MaxRetries = maxRetries,
            RetryDelaySeconds = 1
        };

        await admin.QueueDeclareAsync(options.Queue, durable: true, exclusive: false, autoDelete: false);
        await admin.QueueDeclareAsync(options.DeadLetterQueue, durable: true, exclusive: false, autoDelete: false);
        await admin.QueueDeclareAsync(options.RetryQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = options.Queue
            });

        var services = new ServiceCollection();
        services.AddScoped(_ => new TicketingDbContext(
            new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(fixture.ConnectionString).Options));
        services.AddSingleton<ITicketIssuer>(issuer);
        var provider = services.BuildServiceProvider(validateScopes: true);
        var status = new TicketIssuanceWorkerStatus();
        var worker = new PaymentConfirmedRabbitMqWorker(
            new TestConnectionFactory(connection), provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options), status, NullLogger<PaymentConfirmedRabbitMqWorker>.Instance);
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await WaitUntilAsync(async () =>
            {
                if (worker.ExecuteTask is { IsCompleted: true } execution) await execution;
                return (await admin.QueueDeclarePassiveAsync(options.Queue)).ConsumerCount == 1;
            });

            return new RunningWorker(connection, admin, provider, worker, options);
        }
        catch
        {
            try { await worker.StopAsync(CancellationToken.None); }
            catch { }
            worker.Dispose();
            try { await admin.QueueDeleteAsync(options.Queue); }
            catch { }
            try { await admin.QueueDeleteAsync(options.RetryQueue); }
            catch { }
            try { await admin.QueueDeleteAsync(options.DeadLetterQueue); }
            catch { }
            await admin.DisposeAsync();
            await provider.DisposeAsync();
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task PublishAsync(IChannel channel, string queue, TicketIssuanceEnvelope envelope)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            MessageId = envelope.MessageId,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        };
        var body = JsonSerializer.SerializeToUtf8Bytes(envelope);
        await channel.BasicPublishAsync("", queue, mandatory: true, properties, body);
    }

    private static TicketIssuanceEnvelope CreateEnvelope(Guid messageId, Guid orderId)
    {
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new { orderId }));
        return new TicketIssuanceEnvelope(
            messageId.ToString("N"), PaymentConfirmedOutboxPublisher.EventTypeName, 1,
            DateTimeOffset.UtcNow, orderId.ToString("D"), orderId, payload.RootElement.Clone());
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await condition()) await Task.Delay(50, timeout.Token);
    }

    private sealed class TestConnectionFactory(IConnection connection) : IRabbitMqConnectionFactory
    {
        public bool Enabled => true;
        public IConnection GetConnection() => connection;
    }

    private sealed class RecordingTicketIssuer(bool blockUntilReleased = false, Exception? failure = null) : ITicketIssuer
    {
        private readonly ConcurrentQueue<(Guid OrderId, string Consumer, Guid MessageId)> _calls = new();
        public IReadOnlyCollection<(Guid OrderId, string Consumer, Guid MessageId)> Calls => _calls.ToArray();
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct) =>
            Task.FromResult(new TicketIssuanceResult(1, 0));

        public async Task<TicketIssuanceResult> IssueForPaidOrderAsync(
            Guid orderId, CancellationToken ct, string consumerName, Guid sourceMessageId)
        {
            _calls.Enqueue((orderId, consumerName, sourceMessageId));
            Started.TrySetResult(true);
            if (failure is not null) throw failure;
            if (blockUntilReleased) await Release.Task.WaitAsync(ct);
            return new TicketIssuanceResult(1, 0);
        }
    }

    private sealed class RunningWorker(
        IConnection connection, IChannel admin, ServiceProvider provider,
        PaymentConfirmedRabbitMqWorker worker, TicketIssuanceRabbitOptions options) : IAsyncDisposable
    {
        public IChannel Admin => admin;
        public TicketIssuanceRabbitOptions Options => options;

        public Task StopWorkerAsync() => worker.StopAsync(CancellationToken.None);

        public async ValueTask DisposeAsync()
        {
            try { await worker.StopAsync(CancellationToken.None); }
            finally
            {
                worker.Dispose();
                await admin.QueueDeleteAsync(options.Queue);
                await admin.QueueDeleteAsync(options.RetryQueue);
                await admin.QueueDeleteAsync(options.DeadLetterQueue);
                await admin.DisposeAsync();
                await provider.DisposeAsync();
                await connection.DisposeAsync();
            }
        }
    }
}
