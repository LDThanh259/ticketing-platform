namespace Ticketing.Api;

public sealed class OutboxWorker(
    IConfiguration configuration,
    ILogger<OutboxWorker> logger) : BackgroundService
{
    private readonly bool _enabled = configuration.GetValue("Outbox:Enabled", false);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            logger.LogInformation("Outbox worker is disabled.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            logger.LogDebug("Outbox worker heartbeat.");
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
