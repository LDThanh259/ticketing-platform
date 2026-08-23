namespace Ticketing.Booking.Domain;

/// <summary>
/// Trạng thái của một Order (đơn hàng sau checkout).
/// </summary>
public enum OrderStatus
{
    PendingPayment = 0,
    Paid = 1,
    Expired = 2,
    Cancelled = 3,
    LateSuccessRefundPending = 4
}
