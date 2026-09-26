using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Api;

public sealed class OutboxWorker(
    IConfiguration configuration,
    IOutboxRepository outboxRepository,
    IOutboxPublisher publisher,
    ILogger<OutboxWorker> logger) : BackgroundService
{
    private readonly bool _enabled = configuration.GetValue("Outbox:Enabled", false);
    private readonly int _batchSize = configuration.GetValue("Outbox:BatchSize", 20);
    private readonly int _pollSeconds = configuration.GetValue("Outbox:PollSeconds", 2);
    private readonly int _maxAttempts = Math.Max(configuration.GetValue("Outbox:MaxAttempts", 8), 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        OutboxMetrics.SetBacklogObserver(() =>
            outboxRepository.GetBacklogCountAsync(CancellationToken.None).GetAwaiter().GetResult());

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
        var pending = await outboxRepository.ClaimPendingAsync(_batchSize, stoppingToken);
        foreach (var message in pending)
        {
            try
            {
                await publisher.PublishAsync(message, stoppingToken);
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && stoppingToken.IsCancellationRequested)
                    throw;

                if (ex is OutboxPermanentException || message.Attempts >= _maxAttempts)
                {
                    await outboxRepository.QuarantineAsync(message.Id, message.Attempts, ex.Message, stoppingToken);
                    logger.LogError(
                        ex,
                        "Outbox message {MessageId} quarantined after {Attempts} attempt(s): {Reason}",
                        message.Id,
                        message.Attempts,
                        ex.Message);
                    continue;
                }

                var delaySeconds = Math.Min(300, Math.Pow(2, Math.Min(message.Attempts, 8)));
                var nextAttempt = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
                logger.LogWarning(ex, "Outbox message {MessageId} failed; retry at {NextAttempt}.", message.Id, nextAttempt);
                await outboxRepository.MarkFailedAsync(message.Id, message.Attempts, ex.Message, nextAttempt, stoppingToken);
                continue;
            }

            try
            {
                await outboxRepository.MarkPublishedAsync(message.Id, stoppingToken);
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && stoppingToken.IsCancellationRequested)
                    throw;

                var delaySeconds = Math.Min(300, Math.Pow(2, Math.Min(message.Attempts, 8)));
                var nextAttempt = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
                logger.LogError(
                    ex,
                    "Outbox message {MessageId} was published but acknowledgement failed; retrying at {NextAttempt}.",
                    message.Id,
                    nextAttempt);
                await outboxRepository.MarkFailedAsync(message.Id, message.Attempts, ex.Message, nextAttempt, stoppingToken);
            }
        }
    }
}
