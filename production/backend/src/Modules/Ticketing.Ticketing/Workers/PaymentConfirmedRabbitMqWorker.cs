using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Workers;

public sealed class PaymentConfirmedRabbitMqWorker : BackgroundService
{
    public const string ConsumerName = "ticketing:payment-confirmed:rabbitmq";
    private const string RetryAttemptHeader = "x-ticketing-retry-attempt";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
    private readonly IRabbitMqConnectionFactory _connectionFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TicketIssuanceRabbitOptions _options;
    private readonly TicketIssuanceWorkerStatus _status;
    private readonly ILogger<PaymentConfirmedRabbitMqWorker> _logger;
    private readonly object _activeGate = new();
    private TaskCompletionSource _activeDrained = CompletedSource();
    private int _activeCount;
    private static long _queueBacklog;
    private static long _unacked;

    private static readonly Meter Meter = new("Ticketing.Ticketing.Issuance");
    private static readonly Counter<long> Processed = Meter.CreateCounter<long>("ticket_issuance_processed_total");
    private static readonly Counter<long> Duplicates = Meter.CreateCounter<long>("ticket_issuance_duplicates_total");
    private static readonly Counter<long> Retried = Meter.CreateCounter<long>("ticket_issuance_retried_total");
    private static readonly Counter<long> DeadLettered = Meter.CreateCounter<long>("ticket_issuance_dlq_total");
    private static readonly Histogram<double> PaymentToTicketDelay =
        Meter.CreateHistogram<double>("ticketing_payment_to_ticket_delay_seconds", "s");

    static PaymentConfirmedRabbitMqWorker()
    {
        Meter.CreateObservableGauge("ticket_issuance_queue_backlog", () => Interlocked.Read(ref _queueBacklog), unit: "messages");
        Meter.CreateObservableGauge("ticket_issuance_unacked", () => Interlocked.Read(ref _unacked), unit: "messages");
    }

    public PaymentConfirmedRabbitMqWorker(
        IRabbitMqConnectionFactory connectionFactory,
        IServiceScopeFactory scopeFactory,
        IOptions<TicketIssuanceRabbitOptions> options,
        TicketIssuanceWorkerStatus status,
        ILogger<PaymentConfirmedRabbitMqWorker> logger)
    {
        _connectionFactory = connectionFactory;
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _status = status;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_connectionFactory.Enabled)
        {
            _logger.LogError("Ticket issuance worker requires RabbitMq:Enabled=true.");
            return;
        }

        var attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var stage = "connection";
            var consumers = new List<(IChannel Channel, string Tag, TaskCompletionSource<ShutdownEventArgs> Closed)>();
            CancellationTokenSource? backlogRefreshStop = null;
            Task? backlogRefresh = null;
            try
            {
                stage = "database-schema";
                await WaitForSchemaAsync(stoppingToken);
                stage = "connection";
                var connection = await _connectionFactory.GetConnectionAsync(stoppingToken)
                    ?? throw new IOException("RabbitMQ connection is unavailable.");
                var count = _options.EffectiveConcurrency;
                var basePrefetch = _options.EffectivePrefetch / count;
                var extraPrefetch = _options.EffectivePrefetch % count;

                for (var index = 0; index < count; index++)
                {
                    stage = "channel";
                    var channel = await connection.CreateChannelAsync(
                        new CreateChannelOptions(
                            publisherConfirmationsEnabled: true,
                            publisherConfirmationTrackingEnabled: true),
                        stoppingToken);
                    var closed = new TaskCompletionSource<ShutdownEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var consumerIndex = consumers.Count;
                    consumers.Add((channel, string.Empty, closed));
                    channel.ChannelShutdownAsync += (_, reason) =>
                    {
                        closed.TrySetResult(reason);
                        return Task.CompletedTask;
                    };

                    stage = "topology";
                    var queue = await channel.QueueDeclareAsync(
                        _options.Queue, durable: true, exclusive: false, autoDelete: false,
                        arguments: null, cancellationToken: stoppingToken);
                    Interlocked.Exchange(ref _queueBacklog, queue.MessageCount);
                    await channel.QueueDeclareAsync(
                        _options.DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
                        arguments: null, cancellationToken: stoppingToken);
                    await channel.QueueDeclareAsync(
                        _options.RetryQueue, durable: true, exclusive: false, autoDelete: false,
                        arguments: new Dictionary<string, object?>
                        {
                            ["x-dead-letter-exchange"] = string.Empty,
                            ["x-dead-letter-routing-key"] = _options.Queue
                        },
                        cancellationToken: stoppingToken);

                    var prefetch = (ushort)(basePrefetch + (index < extraPrefetch ? 1 : 0));
                    await channel.BasicQosAsync(0, prefetch, global: false, cancellationToken: stoppingToken);
                    var consumer = new AsyncEventingBasicConsumer(channel);
                    consumer.ReceivedAsync += async (_, delivery) =>
                    {
                        BeginDelivery();
                        try
                        {
                            await RefreshQueueBacklogAsync(channel, stoppingToken);
                            await HandleDeliveryAsync(channel, delivery, stoppingToken);
                        }
                        finally { EndDelivery(); }
                    };

                    stage = "consume";
                    var tag = await channel.BasicConsumeAsync(
                        queue: _options.Queue, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);
                    consumers[consumerIndex] = (channel, tag, closed);
                }

                attempt = 0;
                backlogRefreshStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                backlogRefresh = RefreshQueueBacklogPeriodicallyAsync(connection, backlogRefreshStop.Token);
                _status.SetReady(true);
                _logger.LogInformation(
                    "Ticket issuance worker consuming {Queue} with prefetch {Prefetch} and concurrency {Concurrency}.",
                    _options.Queue, _options.EffectivePrefetch, count);
                var shutdown = Task.WhenAny(consumers.Select(item => item.Closed.Task));
                var stopping = Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
                await Task.WhenAny(shutdown, stopping);
                if (stoppingToken.IsCancellationRequested) break;

                var closedChannel = await shutdown;
                var reason = await closedChannel;
                if (reason.ReplyCode is 403 or 404 or 405 or 406 or 530)
                    throw new InvalidOperationException($"RabbitMQ channel configuration failure ({reason.ReplyCode}).");
                throw new IOException($"RabbitMQ channel closed ({reason.ReplyCode}).");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (RabbitMqFailure.IsPermanent(ex))
            {
                _logger.LogCritical("Ticket issuance worker {Stage} has a permanent configuration error ({ErrorType}).",
                    stage, ex.GetType().Name);
                throw;
            }
            catch (Exception ex)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(attempt++, 5))));
                _logger.LogWarning(
                    "Ticket issuance worker {Stage} failed ({ErrorType}); reconnecting in {DelaySeconds}s.",
                    stage, ex.GetType().Name, delay.TotalSeconds);
                try { await Task.Delay(delay, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
            finally
            {
                _status.SetReady(false);
                backlogRefreshStop?.Cancel();
                if (backlogRefresh is not null) await backlogRefresh;
                backlogRefreshStop?.Dispose();
                await StopConsumersAsync(consumers);
            }
        }
    }

    private async Task HandleDeliveryAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        var properties = delivery.BasicProperties;
        string? orderId = null;
        string? eventType = null;
        try
        {
            var envelope = JsonSerializer.Deserialize<TicketIssuanceEnvelope>(delivery.Body.Span, JsonOptions)
                ?? throw new OutboxPermanentException("Ticket issuance envelope is empty.");
            orderId = envelope.OrderId.ToString("D");
            eventType = envelope.EventType;
            if (!string.Equals(envelope.EventType, PaymentConfirmedOutboxPublisher.EventTypeName, StringComparison.Ordinal)
                || envelope.SchemaVersion != 1
                || envelope.OrderId == Guid.Empty
                || !Guid.TryParseExact(envelope.MessageId, "N", out var messageId)
                || !string.Equals(properties.MessageId, envelope.MessageId, StringComparison.OrdinalIgnoreCase))
                throw new OutboxPermanentException("Ticket issuance envelope has invalid messageId, eventType, version, or orderId.");

            if (!PayloadMatchesOrder(envelope.Payload, envelope.OrderId))
                throw new OutboxPermanentException("Ticket issuance payload orderId does not match the envelope.");

            await using var scope = _scopeFactory.CreateAsyncScope();
            var issuer = scope.ServiceProvider.GetRequiredService<ITicketIssuer>();
            var result = await issuer.IssueForPaidOrderAsync(envelope.OrderId, ct, ConsumerName, messageId);
            Processed.Add(1);
            if (result.WasInboxDuplicate || result.AlreadyIssued > 0) Duplicates.Add(1);
            var delay = (DateTimeOffset.UtcNow - envelope.OccurredAt).TotalSeconds;
            if (delay >= 0) PaymentToTicketDelay.Record(delay);
            _logger.LogInformation(
                "Processed {EventType} message {MessageId} for order {OrderId} as consumer {ConsumerName}; created {Created}, already issued {AlreadyIssued}.",
                envelope.EventType, envelope.MessageId, orderId, ConsumerName, result.Created, result.AlreadyIssued);
            try
            {
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Committed ticket issuance {MessageId} for order {OrderId}; ACK failed ({ErrorType}), closing channel for redelivery.",
                    envelope.MessageId, orderId, ex.GetType().Name);
                try { await channel.CloseAsync(CancellationToken.None); }
                catch { }
            }
            return;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogInformation(
                "Ticket issuance delivery {MessageId} is stopping before commit; leaving it unacked.",
                properties.MessageId);
        }
        catch (Exception ex) when (IsPermanent(ex))
        {
            _logger.LogError(
                "Permanent ticket issuance failure for {MessageId}, order {OrderId}, event {EventType}, consumer {ConsumerName}; routing to DLQ ({ErrorType}).",
                properties.MessageId, orderId, eventType, ConsumerName, ex.GetType().Name);
            if (await PublishReplacementAsync(channel, delivery, _options.DeadLetterQueue, null, ex.GetType().Name, ct))
                DeadLettered.Add(1);
        }
        catch (Exception ex)
        {
            var retryAttempt = GetRetryAttempt(properties.Headers) + 1;
            if (retryAttempt > _options.EffectiveMaxRetries)
            {
                _logger.LogError(
                    "Ticket issuance retries exhausted for {MessageId}, order {OrderId}, event {EventType}, consumer {ConsumerName}; routing to DLQ ({ErrorType}).",
                    properties.MessageId, orderId, eventType, ConsumerName, ex.GetType().Name);
                if (await PublishReplacementAsync(channel, delivery, _options.DeadLetterQueue, null, ex.GetType().Name, ct))
                    DeadLettered.Add(1);
            }
            else
            {
                _logger.LogWarning(
                    "Temporary ticket issuance failure for {MessageId}, order {OrderId}, event {EventType}, consumer {ConsumerName}; scheduling retry {Attempt} ({ErrorType}).",
                    properties.MessageId, orderId, eventType, ConsumerName, retryAttempt, ex.GetType().Name);
                if (await PublishReplacementAsync(channel, delivery, _options.RetryQueue, retryAttempt, null, ct))
                    Retried.Add(1);
            }
        }
    }

    private async Task<bool> PublishReplacementAsync(
        IChannel channel, BasicDeliverEventArgs delivery, string queue, int? retryAttempt,
        string? failureType, CancellationToken ct)
    {
        var published = false;
        try
        {
            var headers = delivery.BasicProperties.Headers is null
                ? new Dictionary<string, object?>()
                : new Dictionary<string, object?>(delivery.BasicProperties.Headers);
            if (retryAttempt is int attempt) headers[RetryAttemptHeader] = attempt;
            else if (string.Equals(queue, _options.DeadLetterQueue, StringComparison.Ordinal))
                headers.Remove(RetryAttemptHeader);
            if (failureType is not null) headers["x-ticketing-failure-type"] = failureType;
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = delivery.BasicProperties.ContentType ?? "application/json",
                MessageId = delivery.BasicProperties.MessageId,
                Timestamp = delivery.BasicProperties.Timestamp,
                CorrelationId = delivery.BasicProperties.CorrelationId,
                Headers = headers,
                Expiration = string.Equals(queue, _options.RetryQueue, StringComparison.Ordinal)
                    ? (_options.EffectiveRetryDelaySeconds * 1000).ToString(CultureInfo.InvariantCulture)
                    : null
            };
            await channel.BasicPublishAsync(
                exchange: string.Empty, routingKey: queue, mandatory: true,
                basicProperties: properties, body: delivery.Body, cancellationToken: ct);
            published = true;
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (published)
            {
                _logger.LogWarning(
                    "Replacement publish to {Queue} was confirmed for {MessageId}, but source ACK failed ({ErrorType}); closing channel for redelivery.",
                    queue, delivery.BasicProperties.MessageId, ex.GetType().Name);
                try { await channel.CloseAsync(CancellationToken.None); }
                catch { }
            }
            else
            {
                _logger.LogError(
                    "Could not confirm replacement publish to {Queue} for {MessageId} ({ErrorType}); retaining original delivery.",
                    queue, delivery.BasicProperties.MessageId, ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
                try
                {
                    await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true,
                        cancellationToken: CancellationToken.None);
                }
                catch { }
            }
        }
        return published;
    }

    private static bool PayloadMatchesOrder(JsonElement payload, Guid orderId)
    {
        if (payload.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in payload.EnumerateObject())
            if (string.Equals(property.Name, "orderId", StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind == JsonValueKind.String
                    && Guid.TryParse(property.Value.GetString(), out var payloadOrderId)
                    && payloadOrderId == orderId;
        return false;
    }

    private static bool IsPermanent(Exception exception) =>
        exception is JsonException or OutboxPermanentException
        || exception is IOutboxFailureClassification { IsPermanent: true };

    private static int GetRetryAttempt(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue(RetryAttemptHeader, out var value)) return 0;
        return value switch
        {
            byte number => number,
            short number => number,
            int number => Math.Max(number, 0),
            long number => (int)Math.Clamp(number, 0, int.MaxValue),
            ulong number => (int)Math.Min(number, int.MaxValue),
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var number) => Math.Max(number, 0),
            _ => 0
        };
    }

    private async Task RefreshQueueBacklogAsync(IChannel channel, CancellationToken ct)
    {
        try
        {
            var queue = await channel.QueueDeclareAsync(
                _options.Queue, durable: true, exclusive: false, autoDelete: false,
                arguments: null, cancellationToken: ct);
            Interlocked.Exchange(ref _queueBacklog, queue.MessageCount);
        }
        catch { }
    }

    private async Task RefreshQueueBacklogPeriodicallyAsync(IConnection connection, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(false, false), ct);
                await RefreshQueueBacklogAsync(channel, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug("Could not sample ticket issuance queue backlog ({ErrorType}).", ex.GetType().Name);
            }

            try { await Task.Delay(TimeSpan.FromSeconds(15), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }

    private async Task WaitForSchemaAsync(CancellationToken ct)
    {
        var logged = false;
        while (!ct.IsCancellationRequested)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TicketingDbContext>();
            var ready = await db.Database.SqlQueryRaw<bool>("""
                SELECT to_regclass('orders') IS NOT NULL
                   AND to_regclass('order_items') IS NOT NULL
                   AND to_regclass('tickets') IS NOT NULL
                   AND to_regclass('ticket_issuance_failures') IS NOT NULL
                   AND to_regclass('inbox_messages') IS NOT NULL AS "Value"
                """).SingleAsync(ct);
            if (ready) return;
            if (!logged)
            {
                _logger.LogInformation("Ticket issuance worker is waiting for database migrations.");
                logged = true;
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    private void BeginDelivery()
    {
        Interlocked.Increment(ref _unacked);
        lock (_activeGate)
        {
            if (_activeCount++ == 0)
                _activeDrained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void EndDelivery()
    {
        Interlocked.Decrement(ref _unacked);
        lock (_activeGate)
            if (--_activeCount == 0) _activeDrained.TrySetResult();
    }

    private async Task StopConsumersAsync(List<(IChannel Channel, string Tag, TaskCompletionSource<ShutdownEventArgs> Closed)> consumers)
    {
        foreach (var consumer in consumers)
        {
            if (!string.IsNullOrEmpty(consumer.Tag))
            {
                try { await consumer.Channel.BasicCancelAsync(consumer.Tag, noWait: false, cancellationToken: CancellationToken.None); }
                catch { }
            }
        }

        Task drained;
        lock (_activeGate) drained = _activeDrained.Task;
        try { await drained.WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (TimeoutException)
        {
            _logger.LogWarning("Timed out waiting for ticket issuance deliveries to finish during shutdown.");
        }

        foreach (var consumer in consumers)
        {
            try { await consumer.Channel.CloseAsync(CancellationToken.None); }
            catch { }
            await consumer.Channel.DisposeAsync();
        }
    }

    private static TaskCompletionSource CompletedSource()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }
}
