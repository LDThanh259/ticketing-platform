using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Payment.Application;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Api;

/// <summary>
/// Nhận webhook PayPal ĐÃ xác minh chữ ký và lưu bền vững công việc xử lý: một provider event
/// (khóa dedup `paypal:{eventId}`) + một outbox message trong CÙNG transaction. Endpoint không
/// tự settlement, không gọi provider và không đổi trạng thái tiền.
/// </summary>
internal static class PayPalWebhookIngress
{
    public static async Task<bool> EnqueueAsync(
        PaymentDbContext db, IOutboxRepository outbox, ICrossModuleUnitOfWork uow,
        PayPalWebhookWorkItem work, CancellationToken ct)
    {
        var eventKey = PayPalWebhookWorkItem.ProviderEventKeyPrefix + work.ProviderEventKey;
        var useUnitOfWork = db.Database.IsRelational();

        if (useUnitOfWork)
        {
            await uow.BeginAsync(ct);
            uow.Enlist(db);
        }

        try
        {
            if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == eventKey, ct))
            {
                if (useUnitOfWork) await uow.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return false;
            }

            db.ProviderEvents.Add(new PaymentProviderEvent
            {
                Id = Guid.NewGuid(), ProviderEventKey = eventKey,
                ProviderReference = work.ProviderReference, EventType = work.EventType,
                ResponseJson = JsonSerializer.Serialize(new
                {
                    eventType = work.EventType, providerReference = work.ProviderReference,
                    transactionReference = work.TransactionReference, amountMinor = work.AmountMinor,
                    currency = work.Currency, status = work.Status.ToString()
                }),
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);

            if (useUnitOfWork)
            {
                await outbox.WriteAsync("payment", work.ProviderEventKey,
                    PayPalWebhookOutboxConsumer.EventTypeName, work,
                    uow.Connection!, uow.Transaction!, ct);
                await uow.CommitAsync(ct);
            }
            else
            {
                await outbox.WriteAsync("payment", work.ProviderEventKey,
                    PayPalWebhookOutboxConsumer.EventTypeName, work, ct);
            }
            return true;
        }
        catch (DbUpdateException)
        {
            if (useUnitOfWork) await uow.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == eventKey, ct)) return false;
            throw;
        }
        catch
        {
            if (useUnitOfWork) await uow.RollbackAsync(ct);
            throw;
        }
    }
}
