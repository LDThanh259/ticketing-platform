namespace Ticketing.Booking.Domain;

/// <summary>
/// Một dòng trong Hold — trỏ tới đúng 1 ghế (InventoryUnitId) HOẶC đúng 1 bucket GA (BucketId),
/// không bao giờ cả hai (CHECK constraint chk_hold_item_target).
/// </summary>
public class HoldItem
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public Guid? InventoryUnitId { get; set; }
    public Guid? BucketId { get; set; }
    public int Quantity { get; set; }

    /// <summary>
    /// D10a (chốt 2026-09-30): thứ tự khách chọn ghế, gán lúc tạo hold theo đúng thứ tự
    /// request (1..N cho các dòng ghế). Dòng GA để null vì không cần thứ tự.
    ///
    /// <para>Cột này là thứ duy nhất cho phép tra lại "vé số N của dòng order ứng với ghế
    /// nào" mà không sắp xếp id. Dòng ghế tạo trước migration có null — coi như dữ liệu
    /// không đủ căn cứ để cấp ghế và từ chối checkout, chứ không đoán.</para>
    /// </summary>
    public int? SelectionOrdinal { get; set; }

    public Hold? Hold { get; set; }
}
