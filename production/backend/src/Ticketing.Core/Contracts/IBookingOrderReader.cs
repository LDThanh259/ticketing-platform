namespace Ticketing.Core.Contracts;

/// <summary>Một dòng vé của order, đã gắn tên hạng vé để dựng biến template.</summary>
public sealed record BookingOrderLineDto(Guid OrderItemId, Guid TicketTypeId, string TicketTypeName, int Quantity);

/// <summary>
/// Dữ liệu order tối thiểu để dựng thông báo booking. Lấy từ DB tại thời điểm dispatch,
/// KHÔNG lấy từ payload outbox và không bao giờ lấy từ request của client.
/// </summary>
public sealed record BookingOrderNotificationDto(
    Guid OrderId,
    Guid BuyerUserId,
    long AmountMinor,
    string Currency,
    Guid ShowId,
    IReadOnlyList<BookingOrderLineDto> Lines,
    string? BuyerEmail = null,
    string? EventName = null,
    DateTime? ShowStartAt = null,
    string? VenueName = null,
    string? VenueAddress = null);

/// <summary>
/// Booking → module khác: đọc dữ liệu order phục vụ thông báo.
/// Booking là module DUY NHẤT biết order → show (order không cột EventId/ShowId), nên
/// contract đặt ở shared kernel và Booking đăng ký implementation.
/// </summary>
public interface IBookingOrderReader
{
    /// <summary>Order cùng dòng vé, hoặc <c>null</c> khi order không tồn tại.</summary>
    Task<BookingOrderNotificationDto?> GetForNotificationAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>Paid hoặc PendingPayment orders for the supplied shows, used for cancellation notices.</summary>
    Task<IReadOnlyList<Guid>> ListNotifiableOrderIdsAsync(
        IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default);
}
