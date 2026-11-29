using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.MapDefinition;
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

    public Task<bool> HasLegacyPublicEventAsync(Guid venueId, CancellationToken ct = default)
        => db.Events.AsNoTracking()
            .AnyAsync(e => e.VenueId == venueId
                && e.Mode == Domain.Enums.EventMode.Offline
                && (e.Status == Domain.Enums.EventStatus.Published
                    || e.Status == Domain.Enums.EventStatus.Completed
                    || (e.Status == Domain.Enums.EventStatus.Cancelled && e.ApprovedAt != null))
                && e.Shows.Any(show => show.MapVersionId == null
                    && !db.ShowMaps.Any(sm => sm.ShowId == show.Id)
                    && show.Status != Domain.Enums.ShowStatus.Cancelled), ct);

    public Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default)
        => db.TicketTypes.AsNoTracking().AnyAsync(t => t.SeatMapSectionId == sectionId
            && !db.ShowMaps.Any(sm => sm.ShowId == t.ShowId)
            && db.Shows.Any(show => show.Id == t.ShowId && show.MapVersionId == null
                && db.Events.Any(e => e.Id == show.EventId
                    && (e.Status == Domain.Enums.EventStatus.Draft
                        || e.Status == Domain.Enums.EventStatus.PendingReview))), ct);

    public async Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default)
        => await db.TicketTypes.AsNoTracking()
            .Where(t => t.SeatMapSectionId == sectionId)
            .Where(t => !db.ShowMaps.Any(sm => sm.ShowId == t.ShowId)
                && db.Shows.Any(show => show.Id == t.ShowId && show.MapVersionId == null
                    && db.Events.Any(e => e.Id == show.EventId
                        && (e.Status == Domain.Enums.EventStatus.Draft
                            || e.Status == Domain.Enums.EventStatus.PendingReview))))
            .GroupBy(t => t.ShowId)
            .Select(group => (int?)group.Sum(t => t.Capacity))
            .MaxAsync(ct);

    public Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default)
        => db.Venues.AsNoTracking()
            .Where(v => v.Id == venueId)
            .Select(v => (Guid?)v.OrganizationId)
            .FirstOrDefaultAsync(ct);

    public Task<bool> IsVenuePublicAsync(Guid venueId, CancellationToken ct = default)
        => db.Events.AsNoTracking()
            .AnyAsync(e => e.VenueId == venueId
                && e.Mode == Domain.Enums.EventMode.Offline
                && (e.Status == Domain.Enums.EventStatus.Published
                    || e.Status == Domain.Enums.EventStatus.Completed)
                && e.Shows.Any(show => (db.ShowMaps.Any(sm => sm.ShowId == show.Id)
                    || show.MapVersionId != null)
                    && show.Status != Domain.Enums.ShowStatus.Cancelled), ct);

    public Task<bool> IsVersionAssignedToPublicShowAsync(Guid versionId, CancellationToken ct = default)
        => db.Events.AsNoTracking()
            .AnyAsync(e => (e.Status == Domain.Enums.EventStatus.Published
                             || e.Status == Domain.Enums.EventStatus.Completed)
                && e.Mode == Domain.Enums.EventMode.Offline
                && e.VenueId != null
                && e.Shows.Any(show => show.MapVersionId == versionId
                    && show.Status != Domain.Enums.ShowStatus.Cancelled), ct);

    // Legacy/unassigned compatibility is based on public offline, non-cancelled,
    // MapVersionId == null; it is not an age-based rule.
    public Task<bool> IsLegacyPublicShowAsync(
        Guid showId, Guid venueId, CancellationToken ct = default)
        => db.Events.AsNoTracking()
            .AnyAsync(e => e.VenueId == venueId
                && e.Mode == Domain.Enums.EventMode.Offline
                && (e.Status == Domain.Enums.EventStatus.Published
                    || e.Status == Domain.Enums.EventStatus.Completed)
                && e.Shows.Any(show => show.Id == showId
                    && show.MapVersionId == null
                    && !db.ShowMaps.Any(sm => sm.ShowId == show.Id)
                    && show.Status != Domain.Enums.ShowStatus.Cancelled), ct);

    public async Task<T> ExecuteWithVenueWriteLockAsync<T>(
        Guid venueId,
        Func<Task<T>> action,
        CancellationToken ct = default)
    {
        if (!db.Database.IsRelational()) return await action();

        // No OpenConnectionAsync: an ambient transaction already holds the connection open,
        // and BeginTransactionAsync below opens it otherwise. Opening here would pin a pool
        // slot for the rest of the scope.
        if (db.Database.CurrentTransaction is not null)
        {
            await LockVenueAsync(venueId, ct);
            return await action();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await LockVenueAsync(venueId, ct);
            var result = await action();
            await transaction.CommitAsync(ct);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }

    private async Task LockVenueAsync(Guid venueId, CancellationToken ct)
    {
        var locked = await db.Venues
            .FromSqlInterpolated($"SELECT * FROM venues WHERE \"Id\" = {venueId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (locked is null)
            throw new NotFoundException(BusinessErrorCodes.VenueNotFound, $"Venue {venueId} not found.");
    }
}
