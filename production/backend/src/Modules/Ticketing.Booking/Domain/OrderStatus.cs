namespace Ticketing.Booking.Domain;

/// <summary>
/// Trạng thái của một Order (đơn hàng sau checkout).
/// </summary>
public enum OrderStatus
{
    PendingPayment = 0,
    Paid = 1,
    Expired = 2,
    LateSuccessRefundPending = 4,
    Refunded = 5,
    RefundPending = 6
}

public static class OrderStatusRules
{
    public static OrderStatus EffectiveStatus(OrderStatus status, DateTime expiresAt, DateTime dbNow) =>
        status == OrderStatus.PendingPayment && expiresAt <= dbNow
            ? OrderStatus.Expired
            : status;

}
