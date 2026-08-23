namespace Ticketing.Booking.Domain;

/// <summary>
/// Trạng thái của một Hold (giỏ hàng giữ chỗ).
/// </summary>
public enum HoldStatus
{
    Active = 0,
    Converted = 1,
    Expired = 2,
    Cancelled = 3
}
