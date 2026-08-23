namespace Ticketing.Inventory.Domain.Enums;

/// <summary>
/// Trạng thái của một InventoryUnit (ghế cụ thể cho 1 show).
/// </summary>
public enum InventoryUnitStatus
{
    /// <summary>Ghế trống, có thể đặt.</summary>
    Available = 0,

    /// <summary>Đang được giữ bởi một Hold (chưa thanh toán).</summary>
    Held = 1,

    /// <summary>Đã bán (đã thanh toán, không thể đặt lại).</summary>
    Sold = 2,

    /// <summary>Bị chặn bởi Organizer/Admin (hỏng, cột che khuất...) — không thể đặt.</summary>
    Blocked = 3
}
