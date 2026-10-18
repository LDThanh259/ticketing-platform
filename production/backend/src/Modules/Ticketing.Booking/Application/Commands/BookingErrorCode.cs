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
    FeePolicyUnavailable,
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

    /// <summary>Actor already has a live hold for this show.</summary>
    ActiveHoldExists,

    /// <summary>A pending order owns the actor's hold until payment or expiry.</summary>
    PendingOrderExists,

    /// <summary>Dữ liệu request không hợp lệ (buyer, terms, boundary).</summary>
    Validation,

    /// <summary>
    /// Các hạng vé trong cùng order không thống nhất currency, hoặc currency đó không
    /// có trong CurrencyCatalog. Order chỉ chứa được một currency nên phải từ chối
    /// chứ không tự chọn — nếu không số tiền sẽ mang nghĩa sai.
    /// </summary>
    CurrencyMismatch,

    /// <summary>Phí organizer và VAT vượt subtotal; payout chưa hỗ trợ thu khoản nợ âm.</summary>
    FeeExceedsTicketSubtotal
}
