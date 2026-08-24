namespace Ticketing.Core.Contracts;

/// <summary>
/// Kiểm tra một Show có được phép subscribe realtime availability hay không
/// (đề án refactor availability §6: "Validate showId tồn tại và public/được phép xem
/// trước khi add group" — không cho client tự truyền showId tùy ý vào group).
///
/// Interface đặt ở Ticketing.Core để Inventory (AvailabilityHub, consume) và
/// Catalog (chủ dữ liệu Show, implement) cùng tham chiếu mà không tạo circular
/// project reference — cùng pattern với <see cref="ICatalogTicketTypeReader"/>.
/// CatalogModuleExtensions đăng ký implementation; test có thể thay fake.
/// </summary>
public interface IShowAccessibilityChecker
{
    /// <returns>true nếu show tồn tại và đang ở trạng thái public/chưa kết thúc
    /// (không Cancelled/Completed); false nếu không tồn tại hoặc đã đóng.</returns>
    Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default);
}
