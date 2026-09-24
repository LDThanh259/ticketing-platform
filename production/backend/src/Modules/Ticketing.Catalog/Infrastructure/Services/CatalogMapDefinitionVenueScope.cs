using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.Catalog.Infrastructure.Persistence;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>Catalog is the source of truth for venue ownership and event lifecycle.</summary>
public sealed class CatalogMapDefinitionVenueScope(CatalogDbContext db) : IMapDefinitionVenueScope
{
    public Task<Guid?> GetVenueOwnerIdAsync(Guid venueId, CancellationToken ct = default)
        => db.Venues.AsNoTracking()
            .Where(v => v.Id == venueId)
            .Select(v => v.OrganizerId)
            .FirstOrDefaultAsync(ct);

    public Task<bool> HasPublishedEventAsync(Guid venueId, CancellationToken ct = default)
        => db.Events.AsNoTracking()
            .AnyAsync(e => e.VenueId == venueId && e.Status == Domain.Enums.EventStatus.Published, ct);

    public Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default)
        => db.TicketTypes.AsNoTracking().AnyAsync(t => t.SeatMapSectionId == sectionId, ct);

    public Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default)
        => db.TicketTypes.AsNoTracking()
            .Where(t => t.SeatMapSectionId == sectionId)
            .OrderByDescending(t => t.Capacity)
            .Select(t => (int?)t.Capacity)
            .FirstOrDefaultAsync(ct);

    public Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default)
        => db.Venues.AsNoTracking()
            .Where(v => v.Id == venueId)
            .Select(v => (Guid?)v.OrganizationId)
            .FirstOrDefaultAsync(ct);
}
