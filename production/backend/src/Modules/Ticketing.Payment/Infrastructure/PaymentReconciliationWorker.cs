using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Infrastructure;

public sealed class PaymentReconciliationWorker(
    IServiceScopeFactory scopes,
    ILogger<PaymentReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var expired = await db.PaymentAttempts
                .Where(x => x.Status == PaymentStatus.Pending && x.ExpiresAt <= DateTime.UtcNow)
                .ToListAsync(stoppingToken);
            foreach (var attempt in expired) attempt.Status = PaymentStatus.Expired;
            if (expired.Count > 0)
            {
                await db.SaveChangesAsync(stoppingToken);
                logger.LogInformation("Payment reconciliation expired {Count} attempts", expired.Count);
            }
        }
    }
}
