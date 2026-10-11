using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// F2 fix (bước 1) — implementation DB-backed của <see cref="ISeatMapReader"/>,
/// thay <see cref="InMemorySeatMapReader"/> (seed từ config) làm nguồn capacity
/// duy nhất cho Catalog. Trước đây Catalog đọc từ config trong khi Inventory
/// provision từ DB -> 2 nguồn sự thật có thể lệch nhau.
///
/// Ngữ nghĩa capacity theo section:
///   - Ga     -> GaCapacity
///   - Seated -> số SeatDefinition đang IsActive thuộc section
/// Khi MapDefinition có API/editor thật, thêm cache-aside TTL ngắn hoặc version
/// column ngay tại đây để invalidate — tránh tái tạo bug lệch dữ liệu ở lớp cache.
/// </summary>
public sealed class DbSeatMapReader(MapDefinitionDbContext db) : ISeatMapReader
{
    public Task<Guid?> GetSectionVenueIdAsync(Guid sectionId, CancellationToken cancellationToken = default)
        => db.Sections.AsNoTracking().Where(s => s.Id == sectionId)
            .Select(s => (Guid?)s.CatalogVenueId).FirstOrDefaultAsync(cancellationToken);

    public async Task<int?> GetSectionCapacityAsync(
        Guid sectionId, CancellationToken cancellationToken = default)
    {
        var section = await db.Sections
            .AsNoTracking()
            .Where(s => s.Id == sectionId)
            .Select(s => new { s.Type, s.GaCapacity })
            .FirstOrDefaultAsync(cancellationToken);

        if (section is null)
            return null; // chưa tồn tại/chưa nạp — giữ nguyên hợp đồng "null = không có"

        if (section.Type == SectionType.Ga)
            return section.GaCapacity ?? 0;

        return await db.Rows
            .AsNoTracking()
            .Where(r => r.SectionId == sectionId)
            .SelectMany(r => r.Seats)
            .CountAsync(s => s.IsActive, cancellationToken);
    }
}
