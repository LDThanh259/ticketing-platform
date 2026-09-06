namespace Ticketing.MapDefinition.Domain;

/// <summary>
/// Bảng phụ lưu ảnh sơ đồ tổng thể của một venue — quyết định Phase 0:
/// KHÔNG sửa Catalog Venue (module đã hoàn thiện); MapDefinition tự quản lý ảnh
/// theo CatalogVenueId (Guid, không FK xuyên module).
/// </summary>
public class VenueMapImage
{
    public Guid Id { get; set; }

    /// <summary>FK logic sang Ticketing.Catalog.Venue — KHÔNG có FK constraint xuyên module.</summary>
    public Guid CatalogVenueId { get; set; }

    /// <summary>URL ảnh sơ đồ tổng thể (tái dùng cơ chế upload của Media module).</summary>
    public string MapImageUrl { get; set; } = default!;

    /// <summary>
    /// Góc xoay ảnh nền theo chiều kim đồng hồ (0 | 90 | 180 | 270).
    /// Hệ tọa độ polygon/seat được lưu SAU khi xoay nên viewer chỉ cần
    /// vẽ ảnh với rotation này mà không phải biến đổi tọa độ khu vực.
    /// </summary>
    public int Rotation { get; set; }

    /// <summary>
    /// Phiên bản để kiểm soát optimistic concurrency. Thay đổi sẽ increment version.
    /// </summary>
    public string Version { get; set; } = default!;

    public DateTime CreatedAt { get; set; }
}
