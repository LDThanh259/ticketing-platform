namespace Ticketing.Core.Contracts;

/// <summary>
/// Ngữ cảnh event tối thiểu mà module khác cần để dựng nội dung thông báo và để
/// kiểm tra phạm vi truy cập.
/// </summary>
/// <param name="EventId">Khóa dùng để chọn template theo phạm vi sự kiện.</param>
/// <param name="Title">Tên sự kiện — biến <c>EventName</c> trong template.</param>
/// <param name="OrganizationId">
/// Tổ chức sở hữu event. Header <c>X-Organization-Id</c> của người gọi KHÔNG đủ để
/// kết luận họ được phép chạm vào event này — phải so với giá trị này.
/// </param>
public sealed record CatalogEventContextDto(
    Guid EventId,
    string Title,
    Guid? OrganizationId,
    Guid? BannerMediaId = null);

/// <summary>
/// Catalog → module khác: tra cứu event theo event hoặc theo suất diễn.
/// Đặt ở shared kernel vì Notification không được tham chiếu Catalog, còn Catalog thì
/// không biết ai đang cần (cùng pattern với <see cref="IShowOrganizationResolver"/>).
///
/// <para><b>Show không mang tên.</b> <c>Show</c> chỉ có Id/EventId/StartAt/EndAt/Status, nên
/// biến "tên suất diễn" của template lấy từ <see cref="CatalogEventContextDto.Title"/> cộng
/// giờ bắt đầu suất diễn — không bịa thêm trường tên ở Catalog.</para>
/// </summary>
public interface ICatalogEventReader
{
    /// <summary>Event theo id, hoặc <c>null</c> khi không tồn tại.</summary>
    Task<CatalogEventContextDto?> GetByEventAsync(Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Event cha của suất diễn, hoặc <c>null</c> khi suất diễn không tồn tại.</summary>
    Task<CatalogEventContextDto?> GetByShowAsync(Guid showId, CancellationToken cancellationToken = default);

    /// <summary>Show IDs thuộc một event, để module khác xử lý lifecycle event.</summary>
    Task<IReadOnlyList<Guid>> GetShowIdsByEventAsync(Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Event của một tổ chức — danh sách event mà ban tổ chức được quản lý.</summary>
    Task<IReadOnlyList<CatalogEventContextDto>> ListByOrganizationAsync(
        Guid organizationId, CancellationToken cancellationToken = default);
}
