using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Booking.Infrastructure.Services;

public sealed class BookingPaymentState(
    BookingDbContext db, ICrossModuleUnitOfWork uow) : IBookingPaymentState
{
    public async Task<BookingPaymentOrderSnapshot?> LockOrderForPaymentAsync(Guid orderId, CancellationToken ct)
    {
        Enlist();
        await LockAsync("SELECT \"Id\" FROM \"orders\" WHERE \"Id\" = @id FOR UPDATE", orderId, ct);

        var order = await db.Orders
            .Include(x => x.Hold)
            .SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null) return null;
        if (order.Hold is null)
            throw new InvalidOperationException($"Order {orderId} has no hold.");

        return new BookingPaymentOrderSnapshot(
            order.Id, order.HoldId, order.ActorId, order.Status, order.ExpiresAt,
            order.BuyerTotalMinor, order.Currency, order.Hold.ShowId);
    }

    public async Task<BookingPaymentHoldSnapshot> LockHoldForPaymentAsync(Guid holdId, CancellationToken ct)
    {
        Enlist();
        await LockAsync("SELECT \"Id\" FROM \"holds\" WHERE \"Id\" = @id FOR UPDATE", holdId, ct);

        var hold = await db.Holds.Include(x => x.Items).SingleAsync(x => x.Id == holdId, ct);
        return new BookingPaymentHoldSnapshot(
            hold.ActorId,
            hold.Items.Select(item => new BookingPaymentHoldItem(
                item.InventoryUnitId, item.BucketId, item.Quantity)).ToArray());
    }

    public async Task MarkPaidAsync(Guid orderId, Guid holdId, DateTime paidAt, CancellationToken ct)
    {
        Enlist();
        var order = await db.Orders.SingleAsync(x => x.Id == orderId, ct);
        var hold = await db.Holds.SingleAsync(x => x.Id == holdId, ct);
        hold.Status = HoldStatus.Converted;
        order.Status = OrderStatus.Paid;
        order.PaidAt = paidAt;
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkLateSuccessRefundPendingAsync(Guid orderId, CancellationToken ct)
    {
        Enlist();
        var order = await db.Orders.SingleAsync(x => x.Id == orderId, ct);
        if (order.Status != OrderStatus.Paid)
            order.Status = OrderStatus.LateSuccessRefundPending;
        await db.SaveChangesAsync(ct);
    }

    public async Task<BookingRefundOrderSnapshot> LockOrderForRefundAsync(Guid orderId, CancellationToken ct)
    {
        Enlist();
        await LockAsync("SELECT \"Id\" FROM \"orders\" WHERE \"Id\" = @id FOR UPDATE", orderId, ct);

        var order = await db.Orders.SingleAsync(x => x.Id == orderId, ct);
        await db.Entry(order).ReloadAsync(ct);
        return new BookingRefundOrderSnapshot(
            order.BuyerTotalMinor,
            order.TicketSubtotalMinor,
            order.PlatformFeeMinor,
            order.PayoutStatus,
            order.RefundFeeRulesJson);
    }

    public async Task ApplyRefundAsync(
        Guid orderId,
        OrderStatus status,
        long? platformFeeRefundedMinor,
        long? organizerPayableMinor,
        CancellationToken ct)
    {
        Enlist();
        var order = await db.Orders.SingleAsync(x => x.Id == orderId, ct);
        order.Status = status;
        if (platformFeeRefundedMinor is long feeRefunded && organizerPayableMinor is long organizerPayable)
        {
            order.PlatformFeeRefundedMinor = feeRefunded;
            order.OrganizerPayableMinor = organizerPayable;
            order.PayoutStatus = PayoutStatus.Calculated;
            order.PayoutReconciledAt = null;
            order.PayoutReconciledBy = null;
            order.PayoutScheduledAt = null;
            order.PayoutScheduledBy = null;
            order.PayoutReference = null;
            order.PayoutConfirmedAt = null;
            order.PayoutConfirmedBy = null;
        }

        await db.SaveChangesAsync(ct);
    }

    private void Enlist()
    {
        if (uow.Transaction is null)
            throw new InvalidOperationException("Booking payment state requires an active caller transaction.");
        if (db.Database.CurrentTransaction is null)
            uow.Enlist(db);
    }

    private async Task LockAsync(string sql, Guid id, CancellationToken ct)
    {
        var connection = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        await using var command = new NpgsqlCommand(sql, connection, uow.Transaction);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteScalarAsync(ct);
    }
}
