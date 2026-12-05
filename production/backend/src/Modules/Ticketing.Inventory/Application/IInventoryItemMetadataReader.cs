namespace Ticketing.Inventory.Application;

/// <summary>
/// D10a: metadata của một ghế cụ thể, đọc theo contract thay vì để Booking mở
/// InventoryDbContext.
/// </summary>
/// <param name="TicketTypeId">Hạng vé sở hữu ghế — dùng để tra section của hạng vé reserved.</param>
/// <param name="RowLabel">Hàng của ghế, denormalize lúc Provision và bất biến sau đó.</param>
/// <param name="SeatNumber">Số ghế, denormalize lúc Provision và bất biến sau đó.</param>
/// <param name="ShowId">Suất diễn sở hữu ghế.</param>
public sealed record InventorySeatMetadata(
    Guid InventoryUnitId, Guid ShowId, Guid TicketTypeId, string RowLabel, string SeatNumber,
    Guid SeatDefinitionId = default)
{
    /// <summary>
    /// Nhãn ghế dạng hiển thị, ví dụ "A-12". Không suy ra lại từ SeatDefinition ở thời điểm đọc
    /// vì định nghĩa ghế có thể đổi theo map version.
    /// </summary>
    public string SeatLabel =>
        string.IsNullOrWhiteSpace(RowLabel) ? SeatNumber
        : string.IsNullOrWhiteSpace(SeatNumber) ? RowLabel
        : $"{RowLabel}-{SeatNumber}";
}

/// <summary>
/// Contract đọc metadata tồn kho cho Booking (D10a). Đặt cùng module Inventory vì
/// <c>IInventoryReservationService</c> cũng ở đây và Booking đã tham chiếu project này.
///
/// <para>Booking cần hạng vé + nhãn ghế để chụp vào allocation lúc tạo order, và hạng vé của
/// bucket GA để định giá. Trước đó Booking đọc thẳng <c>InventoryDbContext</c> — phụ thuộc vào
/// bảng nội bộ của module khác. Giờ đi qua contract này để ranh giới module được giữ khi
/// schema Inventory đổi.</para>
/// </summary>
public interface IInventoryItemMetadataReader
{
    /// <summary>
    /// Metadata ghế theo inventory unit id. Ghế không tồn tại thì không có trong kết quả — phía
    /// gọi phải tự xử lý, không tự chế giá trị thay thế.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, InventorySeatMetadata>> GetSeatsAsync(
        IReadOnlyCollection<Guid> inventoryUnitIds,
        CancellationToken cancellationToken = default);

    /// <summary>Hạng vé của bucket GA thuộc show. Bucket không tồn tại hoặc khác show thì bị bỏ qua.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> GetBucketTicketTypeIdsAsync(
        Guid showId, IReadOnlyCollection<Guid> bucketIds,
        CancellationToken cancellationToken = default);
}
