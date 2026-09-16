using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;
using Ticketing.Payment.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;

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
            var provider = scope.ServiceProvider.GetRequiredService<IPaymentProvider>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();
            var uow = scope.ServiceProvider.GetRequiredService<ICrossModuleUnitOfWork>();
            var expired = await db.PaymentAttempts
                .Where(x => x.Status == PaymentStatus.Pending && x.ExpiresAt <= DateTime.UtcNow)
                .ToListAsync(stoppingToken);
            foreach (var attempt in expired) attempt.Status = PaymentStatus.Expired;
            if (expired.Count > 0)
            {
                await db.SaveChangesAsync(stoppingToken);
                logger.LogInformation("Payment reconciliation expired {Count} attempts", expired.Count);
            }

            var unknown = await db.PaymentAttempts
                .Where(x => x.Provider == provider.ProviderName && x.Status == PaymentStatus.UnknownPendingReconciliation)
                .OrderBy(x => x.CreatedAt).Take(1).ToListAsync(stoppingToken);
            foreach (var attempt in unknown)
            {
                try
                {
                    var result = await provider.QueryPaymentAsync(attempt.ProviderReference, stoppingToken);
                    logger.LogInformation("Payment reconciliation queried {AttemptId}: {Status}", attempt.Id, result.Status);
                }
                catch (HttpRequestException ex)
                {
                    logger.LogWarning(ex, "Payment reconciliation query failed for {AttemptId}", attempt.Id);
                }
            }

            var refunds = await db.PaymentExceptions
                .Where(x => x.Type == "RefundPendingProviderConfirmation"
                    && x.Status == PaymentExceptionStatus.Pending
                    && x.ProviderRefundReference != null)
                .OrderBy(x => x.CreatedAt).Take(1).ToListAsync(stoppingToken);
            foreach (var refund in refunds)
            {
                try
                {
                    var result = await provider.QueryRefundAsync(refund.ProviderRefundReference!, stoppingToken);
                    if (result.Status != PaymentProviderStatus.Succeeded) continue;
                    var attempt = await db.PaymentAttempts.FindAsync([refund.PaymentAttemptId], stoppingToken);
                    if (attempt is null) continue;
                    await uow.BeginAsync(stoppingToken); uow.Enlist(db);
                    refund.Status = PaymentExceptionStatus.Refunded;
                    attempt.Status = PaymentStatus.Refunded; attempt.RefundedAt ??= DateTime.UtcNow;
                    await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.refunded",
                        new { attemptId = attempt.Id, providerRefundReference = refund.ProviderRefundReference },
                        uow.Connection!, uow.Transaction, stoppingToken);
                    await db.SaveChangesAsync(stoppingToken);
                    await uow.CommitAsync(stoppingToken);
                }
                catch (HttpRequestException ex)
                {
                    logger.LogWarning(ex, "Refund reconciliation query failed for {ExceptionId}", refund.Id);
                }
            }
        }
    }
}
