using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Booking.Infrastructure.Workers;

public sealed class BookingRateLimitCleanupWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<BookingRateLimitCleanupWorker> logger) : BackgroundService
{
    private const int BatchSize = 1_000;
    private readonly long _retentionMilliseconds = Math.Max(
        60_000L,
        (long)Math.Ceiling(configuration.GetValue<TimeSpan?>("Booking:RateLimit:Window")?.TotalMilliseconds * 2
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
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
                    deleted = await db.Database.ExecuteSqlInterpolatedAsync($"""
                        WITH expired AS (
                            SELECT "Policy", "Scope", "KeyHash", "WindowStartUnixMilliseconds"
                            FROM "booking_rate_limit_counters"
                            WHERE "WindowStartUnixMilliseconds" <
                                FLOOR(EXTRACT(EPOCH FROM NOW()) * 1000)::bigint - {_retentionMilliseconds}
                            ORDER BY "WindowStartUnixMilliseconds"
                            LIMIT {BatchSize}
                            FOR UPDATE SKIP LOCKED
                        )
                        DELETE FROM "booking_rate_limit_counters" AS c
                        USING expired AS e
                        WHERE c."Policy" = e."Policy" AND c."Scope" = e."Scope"
                          AND c."KeyHash" = e."KeyHash"
                          AND c."WindowStartUnixMilliseconds" = e."WindowStartUnixMilliseconds";
                        """, stoppingToken);

                    if (deleted == BatchSize)
                        await Task.Delay(TimeSpan.FromMilliseconds(50), stoppingToken);
                }
                while (deleted == BatchSize);

                if (deleted > 0)
                    logger.LogInformation("Deleted expired Booking rate limit rows.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Booking rate limit cleanup failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
