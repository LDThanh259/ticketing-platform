using Microsoft.Extensions.Hosting;
using Ticketing.Admission.Api;

namespace Ticketing.Admission.Infrastructure.Workers;

public sealed class AdmissionRateLimitCleanupWorker(
    PostgresAdmissionRateLimitStore store,
    IConfiguration configuration,
    ILogger<AdmissionRateLimitCleanupWorker> logger) : BackgroundService
{
    private const int BatchSize = 1_000;
    private readonly long _retentionMilliseconds = Math.Max(
        60_000L,
        (long)Math.Ceiling(
            configuration.GetValue<TimeSpan?>("Admission:RateLimit:Window")?.TotalMilliseconds * 2
            ?? 120_000));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int deleted;
                do
                {
                    deleted = await store.DeleteExpiredAsync(_retentionMilliseconds, stoppingToken);
                    if (deleted >= BatchSize)
                        await Task.Delay(TimeSpan.FromMilliseconds(50), stoppingToken);
                }
                while (deleted >= BatchSize);

                if (deleted > 0)
                    logger.LogInformation("Deleted expired Admission rate limit rows.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Admission rate limit cleanup failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
