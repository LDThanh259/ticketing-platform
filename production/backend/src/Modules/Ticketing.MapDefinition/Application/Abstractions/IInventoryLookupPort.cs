namespace Ticketing.MapDefinition.Application.Abstractions;

/// <summary>
/// Cổng đọc chéo module sang Inventory để kiểm tra ghế có đang bị đơn hàng/giữ chỗ
/// tham chiếu hay không — phục vụ guard trước khi xóa/tắt ghế trong Map Editor.
///
/// Đi theo đúng pattern đã dùng cho <see cref="ISeatMapReader"/> (Catalog đọc
/// MapDefinition qua interface + DI). Inventory module sẽ implement khi có bảng
/// seat-level (order_seats / seat_holds — ADR-010); trước đó dùng
/// <see cref="NoOpInventoryLookupPort"/> trả về danh sách rỗng có chủ đích (không
/// chặn xóa) và ghi log cảnh báo để không âm thầm bỏ qua guard.
/// </summary>
public interface IInventoryLookupPort
{
    /// <summary>
    /// Trả về subset các <paramref name="seatDefinitionIds"/> đang có đơn hàng
    /// hoặc giữ chỗ (hold) hoạt động. Danh sách rỗng = không ghế nào bị ràng buộc.
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetSeatIdsWithActiveHoldsOrOrdersAsync(
        IEnumerable<Guid> seatDefinitionIds,
        CancellationToken cancellationToken = default);
}
