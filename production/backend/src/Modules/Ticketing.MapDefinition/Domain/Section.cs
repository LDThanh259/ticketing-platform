namespace Ticketing.MapDefinition.Domain;

/// <summary>
/// Một khu vực trong venue (Khán đài A, Fanpit...) — thuộc về 1 venue của Catalog.
/// KHÔNG sở hữu Venue riêng (xung đột Catalog đã giải quyết Phase 0): Section tham chiếu
/// CatalogVenueId (Guid, không có FK constraint xuyên module).
/// MapDefinition chỉ sở hữu "sơ đồ ghế bên trong 1 venue đã có".
/// </summary>
public class Section
{
    public Guid Id { get; set; }

    /// <summary>FK logic sang Ticketing.Catalog.Venue — KHÔNG có FK constraint xuyên module.</summary>
    public Guid CatalogVenueId { get; set; }

    public string Name { get; set; } = default!;
    public SectionType Type { get; set; }

    /// <summary>Tọa độ hiển thị trên bản đồ — CHỈ để vẽ UI, không phải nguồn sự thật về ghế.</summary>
    public string? PolygonPointsJson { get; set; }

    public string? Color { get; set; }

    /// <summary>Chỉ có ý nghĩa khi Type = Ga.</summary>
    public int? GaCapacity { get; set; }

    public ICollection<Row> Rows { get; set; } = new List<Row>();
}
