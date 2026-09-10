using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// Implementation đọc MapDefinitionDbContext — thay thế InMemorySeatMapReader khi
/// MapDefinition có schema thật (theo comment sẵn có trong InMemorySeatMapReader).
/// Chỉ đọc Section/Row/SeatDefinition đang active.
/// </summary>
public sealed class MapDefinitionReader(MapDefinitionDbContext db) : IMapDefinitionReader
{
    public async Task<SectionLayout?> GetSectionLayoutAsync(
        Guid sectionId, CancellationToken ct = default)
    {
        var section = await db.Sections
            .AsNoTracking()
            .Where(s => s.Id == sectionId)
            .Select(s => new { s.Id, s.Type, s.GaCapacity })
            .FirstOrDefaultAsync(ct);

        if (section is null)
            return null;

        // Seated → gom Row+SeatDefinition active; Ga → rỗng
        var seats = new List<SeatLayoutItem>();
        if (section.Type == SectionType.Seated)
        {
            seats = await db.Rows
                .AsNoTracking()
                .Where(r => r.SectionId == sectionId)
                .OrderBy(r => r.DisplayOrder)
                .SelectMany(r => r.Seats
                    .Where(s => s.IsActive)
                    .Select(s => new SeatLayoutItem(s.Id, r.RowLabel, s.SeatNumber)))
                .ToListAsync(ct);
        }

        return new SectionLayout(section.Id, section.Type, section.GaCapacity, seats);
    }
}

public sealed class DbMapVersionReader(MapDefinitionDbContext db) : IMapVersionReader
{
    public Task<Guid?> GetVenueIdAsync(Guid versionId, CancellationToken ct = default)
        => db.MapVersions.AsNoTracking().Where(v => v.Id == versionId)
            .Select(v => (Guid?)v.CatalogVenueId).FirstOrDefaultAsync(ct);
}
