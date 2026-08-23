using Ticketing.MapDefinition.Domain;

namespace Ticketing.MapDefinition.Application.Abstractions;

/// <summary>
/// Layout tĩnh của một Section — dùng bởi Inventory consumer khi Instantiate
/// (ADR-010): đọc layout thật từ MapDefinitionDbContext để sinh InventoryUnit/Bucket.
/// </summary>
public interface IMapDefinitionReader
{
    /// <summary>
    /// Layout của section. Trả null nếu section không tồn tại.
    /// Nếu Type = Seated → Seats có dữ liệu; nếu Type = Ga → GaCapacity có giá trị.
    /// </summary>
    Task<SectionLayout?> GetSectionLayoutAsync(Guid sectionId, CancellationToken ct = default);
}

/// <summary>Layout của một Section (chỉ đọc, dùng cho provisioning).</summary>
public sealed record SectionLayout(
    Guid SectionId,
    SectionType Type,
    int? GaCapacity,
    IReadOnlyList<SeatLayoutItem> Seats);

/// <summary>Một ghế trong layout — RowLabel/SeatNumber denormalize vào InventoryUnit.</summary>
public sealed record SeatLayoutItem(Guid SeatDefinitionId, string RowLabel, string SeatNumber);
