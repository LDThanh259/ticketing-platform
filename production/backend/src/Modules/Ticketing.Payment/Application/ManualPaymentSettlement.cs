using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Payment.Domain;

namespace Ticketing.Payment.Application;

public sealed record ManualPaymentReceipt(Guid OrderId, Guid OrganizationId, Guid[] ShowIds,
    Guid OperatorId, string Method, string Reference, long AmountMinor, string Currency, string Reason);

public sealed record ManualPaymentResult(string Outcome, Guid? AttemptId = null);

public sealed partial class PaymentSettlementService
{
    // Offline receipts never overwrite provider attempts. Payment + inventory + event + audit
    // commit together; the normal payment.confirmed consumer issues tickets afterwards.
    public async Task<ManualPaymentResult> ConfirmManualPaymentAsync(
        ManualPaymentReceipt receipt, IAuditLogWriter audit, CancellationToken ct)
    {
        if (receipt.Method is not ("Cash" or "BankTransfer") || receipt.AmountMinor <= 0
            || string.IsNullOrWhiteSpace(receipt.Reference) || receipt.Reference.Trim().Length > 100
            || string.IsNullOrWhiteSpace(receipt.Reason) || receipt.Reason.Trim().Length > 500)
            return new("invalid_manual_receipt");

        var now = await uow.BeginAsync(ct);
        uow.Enlist(db);
        var order = await bookingState.LockOrderForPaymentAsync(receipt.OrderId, ct);
        if (order is null || !receipt.ShowIds.Contains(order.ShowId)) return new("order_not_found");
        var reference = "manual:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{receipt.OrganizationId:N}:{receipt.Method}:{receipt.Reference.Trim().ToUpperInvariant()}")));
        var previous = await db.PaymentAttempts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProviderReference == reference, ct);
        if (previous is not null)
            return previous.OrderId == receipt.OrderId && previous.Status == PaymentStatus.Paid
                && previous.AmountMinor == receipt.AmountMinor && previous.Currency == receipt.Currency
                ? new("already_confirmed", previous.Id) : new("receipt_already_used");
        if (!order.IsPendingPayment || order.ExpiresAt <= now) return new("order_not_payable");
        if (order.BuyerTotalMinor != receipt.AmountMinor || order.Currency != receipt.Currency)
            return new("receipt_amount_mismatch");
        // Even an old online attempt can receive a delayed provider callback. Require a
        // separate order instead of recording a second payment against that checkout.
        if (await db.PaymentAttempts.AnyAsync(x => x.OrderId == order.OrderId, ct))
            return new("order_has_payment_attempt");
        if (!await showAccessibility.IsSubscribableAsync(order.ShowId, ct)) return new("show_not_sellable");
        var hold = await bookingState.LockHoldForPaymentAsync(order.HoldId, ct);
        if (hold.ActorId != order.ActorId) return new("hold_actor_mismatch");
        var seats = hold.Items.Where(x => x.InventoryUnitId.HasValue).Select(x => x.InventoryUnitId!.Value).ToArray();
        var buckets = hold.Items.Where(x => x.BucketId.HasValue).GroupBy(x => x.BucketId!.Value)
            .ToDictionary(x => x.Key, x => x.Sum(i => i.Quantity));
        var attempt = new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = order.OrderId, ActorId = order.ActorId,
            IdempotencyKey = reference, Provider = receipt.Method, ProviderReference = reference,
            ProviderTransactionReference = receipt.Reference.Trim(), AmountMinor = order.BuyerTotalMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, CreatedAt = now,
            ExpiresAt = order.ExpiresAt, LastReconciledAt = now
        };
        db.PaymentAttempts.Add(attempt);
        db.ProviderFeeRecords.Add(new ProviderFeeRecord
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Currency = order.Currency,
            Status = receipt.Method == "Cash" ? ProviderFeeStatus.Reconciled : ProviderFeeStatus.Unknown,
            AmountMinor = receipt.Method == "Cash" ? 0 : null,
            Source = receipt.Method == "Cash" ? "cash_receipt" : null,
            ReferenceId = receipt.Method == "Cash" ? reference : null,
            ReportedAt = receipt.Method == "Cash" ? now : null
        });
        await db.SaveChangesAsync(ct);
        // Reserve the unique unresolved-attempt slot before selling inventory. An online
        // checkout racing this receipt must wait, then recheck the order before contacting its provider.
        await inventory.MarkSoldAsync(order.HoldId, now, seats, buckets, ct);
        await bookingState.MarkPaidAsync(order.OrderId, order.HoldId, now, ct);
        attempt.Status = PaymentStatus.Paid;
        attempt.PaidAt = now;
        await db.SaveChangesAsync(ct);
        await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.confirmed",
            new { attemptId = attempt.Id, orderId = order.OrderId }, uow.Connection!, uow.Transaction, ct);
        await audit.WriteInTransactionAsync(new AuditLogEntry(Guid.NewGuid(), receipt.OperatorId,
            "payment.manual.confirmed", "order", order.OrderId.ToString(),
            AuditMetadata.From(("method", receipt.Method), ("reference", receipt.Reference.Trim()),
                ("reason", receipt.Reason.Trim()), ("amountMinor", receipt.AmountMinor.ToString()),
                ("currency", receipt.Currency)), null, null, now), uow.Connection!, uow.Transaction!, ct);
        await uow.CommitAsync(ct);
        return new("confirmed", attempt.Id);
    }
}
