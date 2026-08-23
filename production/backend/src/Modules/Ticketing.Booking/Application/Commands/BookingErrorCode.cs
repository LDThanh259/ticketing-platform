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
    TicketTypeNotActive
}
