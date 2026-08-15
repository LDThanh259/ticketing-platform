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
    private readonly int _maxAttempts = configuration.GetValue("Outbox:MaxAttempts", 8);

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
                var pending = await outboxRepository.ClaimPendingAsync(_batchSize, stoppingToken);
                foreach (var message in pending)
                {
                    try
                    {
                        await publisher.PublishAsync(message, stoppingToken);
                        await outboxRepository.MarkPublishedAsync(message.Id, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        var delaySeconds = Math.Min(300, Math.Pow(2, Math.Min(message.Attempts, 8)));
                        var nextAttempt = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
                        if (message.Attempts >= _maxAttempts)
                        {
                            nextAttempt = DateTimeOffset.UtcNow.AddHours(1);
                            logger.LogError(ex, "Outbox message {MessageId} exceeded max attempts; delaying retry.", message.Id);
                        }
                        else
                        {
                            logger.LogWarning(ex, "Outbox message {MessageId} failed; retry at {NextAttempt}.", message.Id, nextAttempt);
                        }

                        await outboxRepository.MarkFailedAsync(message.Id, ex.Message, nextAttempt, stoppingToken);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Outbox worker loop failed.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_pollSeconds), stoppingToken);
        }
    }
}
