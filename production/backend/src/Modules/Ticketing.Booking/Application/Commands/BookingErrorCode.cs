namespace Ticketing.Booking.Application.Commands;

/// <summary>
/// Mã lỗi nghiệp vụ Booking (theo spec mục 6).
/// Map sang HTTP status qua CreateHoldResult → BaseException.
/// </summary>
public enum BookingErrorCode
{
    InventoryUnavailable,
    HoldExpired,
    HoldNotOwned,
    OrderAlreadyCreated,
    PriceChanged,
    IdempotencyKeyReused,
    HoldExpiringTooSoon,
    ConcurrentModification,
    DuplicateSeatInRequest,
    OrderQuantityOutOfRange,
    TicketTypeNotFound,
    TicketTypeNotActive,

    /// <summary>Hold đã kết thúc (Cancelled/Expired) nên không thể chuyển thành order.</summary>
    HoldNotActive,

    /// <summary>Bản ghi idempotency Completed nhưng resource tương ứng không còn đọc được.</summary>
    IdempotencyReplayUnavailable,

    /// <summary>Dữ liệu request không hợp lệ (buyer, terms, boundary).</summary>
    Validation
}
