using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Booking.Infrastructure.Workers;

public sealed class BookingIdempotencyCleanupWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<BookingIdempotencyCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
                var deleted = await db.Database.ExecuteSqlRawAsync("""
                    WITH expired AS (
                        SELECT "Id"
                        FROM "booking_idempotency_records"
                        WHERE "ExpiresAt" <= NOW()
                        ORDER BY "ExpiresAt", "Id"
                        LIMIT 1000
                        FOR UPDATE SKIP LOCKED
                    )
                    DELETE FROM "booking_idempotency_records" r
                    USING expired e
                    WHERE r."Id" = e."Id";
                    """, stoppingToken);
                if (deleted > 0)
                    logger.LogInformation("Deleted {Count} expired booking idempotency records.", deleted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Booking idempotency cleanup failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
