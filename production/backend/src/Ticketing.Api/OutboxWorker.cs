using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Api;

public sealed class OutboxWorker(
    IConfiguration configuration,
    IOutboxRepository outboxRepository,
    IOutboxPublisher publisher,
    ILogger<OutboxWorker> logger) : BackgroundService
{
    private readonly bool _enabled = configuration.GetValue("Outbox:Enabled", false);
    private readonly int _batchSize = Math.Max(configuration.GetValue("Outbox:BatchSize", 20), 1);
    private readonly int _pollSeconds = Math.Max(configuration.GetValue("Outbox:PollSeconds", 2), 1);
    private readonly int _maxAttempts = Math.Max(configuration.GetValue("Outbox:MaxAttempts", 8), 1);
    private readonly TimeSpan _leaseRenewInterval = TimeSpan.FromSeconds(
        Math.Max(1, configuration.GetValue("Outbox:LeaseSeconds", 30) / 3));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        OutboxMetrics.SetBacklogObserver(() => outboxRepository.GetBacklogCountAsync(CancellationToken.None).GetAwaiter().GetResult());
        OutboxMetrics.SetQuarantinedObserver(() => outboxRepository.GetQuarantinedCountAsync(CancellationToken.None).GetAwaiter().GetResult());
        OutboxMetrics.SetOldestPendingAgeObserver(() => outboxRepository.GetOldestPendingAgeSecondsAsync(CancellationToken.None).GetAwaiter().GetResult());

        if (!_enabled)
        {
            logger.LogInformation("Outbox worker is disabled.");
            return;
        }

        logger.LogInformation("Outbox worker started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Outbox worker loop failed.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_pollSeconds), stoppingToken);
        }
    }

    internal async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        // Claim one message at a time. Claiming a batch and processing it sequentially lets
        // the later messages lose their lease before their processing even starts.
        for (var i = 0; i < _batchSize; i++)
        {
            var pending = await outboxRepository.ClaimPendingAsync(1, stoppingToken);
            if (pending.Count == 0) return;
            await ProcessAsync(pending[0], stoppingToken);
        }
    }

    private async Task ProcessAsync(OutboxMessage message, CancellationToken stoppingToken)
    {
        using var correlationScope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["CorrelationId"] = message.CorrelationId ?? string.Empty
        });
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeat = KeepLeaseAliveAsync(message, processing);

        try
        {
            await publisher.PublishAsync(message, processing.Token);
        }
        catch (Exception ex)
        {
            processing.Cancel();
            await heartbeat;
            if (ex is OperationCanceledException && stoppingToken.IsCancellationRequested)
                throw;

            await HandleFailureAsync(message, ex, stoppingToken);
            return;
        }

        processing.Cancel();
        await heartbeat;

        try
        {
            if (!await outboxRepository.MarkPublishedAsync(message.Id, message.Attempts, stoppingToken))
            {
                logger.LogWarning("Outbox acknowledgement for {MessageId} skipped because its lease is no longer owned.", message.Id);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            var nextAttempt = DateTimeOffset.UtcNow.AddSeconds(RetryDelaySeconds(message.Attempts));
            logger.LogError(ex,
                "Outbox message {MessageId} was published but acknowledgement failed; retrying at {NextAttempt}.",
                message.Id, nextAttempt);
            await outboxRepository.MarkFailedAsync(message.Id, message.Attempts, ex.Message, nextAttempt, stoppingToken);
        }
    }

    private async Task KeepLeaseAliveAsync(OutboxMessage message, CancellationTokenSource processing)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_leaseRenewInterval, processing.Token);
                if (await outboxRepository.RenewLeaseAsync(message.Id, message.Attempts, processing.Token))
                    continue;

                logger.LogWarning("Outbox lease for {MessageId} was lost while processing.", message.Id);
                processing.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (processing.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not renew outbox lease for {MessageId}; stopping this delivery attempt.", message.Id);
            processing.Cancel();
        }
    }

    private async Task HandleFailureAsync(OutboxMessage message, Exception ex, CancellationToken stoppingToken)
    {
        if (ex is OutboxPermanentException || message.Attempts >= _maxAttempts)
        {
            await outboxRepository.QuarantineAsync(message.Id, message.Attempts, ex.Message, stoppingToken);
            logger.LogError(ex,
                "Outbox message {MessageId} quarantined after {Attempts} attempt(s): {Reason}",
                message.Id, message.Attempts, ex.Message);
            return;
        }

        var nextAttempt = DateTimeOffset.UtcNow.AddSeconds(RetryDelaySeconds(message.Attempts));
        logger.LogWarning(ex, "Outbox message {MessageId} failed; retry at {NextAttempt}.", message.Id, nextAttempt);
        await outboxRepository.MarkFailedAsync(message.Id, message.Attempts, ex.Message, nextAttempt, stoppingToken);
    }

    private static double RetryDelaySeconds(int attempts) => Math.Min(300, Math.Pow(2, Math.Min(attempts, 8)));
}
