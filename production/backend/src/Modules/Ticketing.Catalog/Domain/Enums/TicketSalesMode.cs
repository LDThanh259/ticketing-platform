namespace Ticketing.Catalog.Domain.Enums;

/// <summary>
/// Chế độ bán và liên kết sơ đồ của TicketType trong một suất diễn.
/// </summary>
public enum TicketSalesMode
{
    /// <summary>Khởi tạo từ wizard sự kiện, chưa chọn chế độ hoặc chưa gắn khu vực.</summary>
    Unconfigured = 0,

    /// <summary>Vé GA chung, bán tự do theo số lượng không dùng sơ đồ chỗ ngồi.</summary>
    GeneralAdmission = 1,

    /// <summary>Gắn chặt 1-1 vào một khu vực (GA hoặc ghế cố định) trên sơ đồ của suất.</summary>
    Mapped = 2
}
