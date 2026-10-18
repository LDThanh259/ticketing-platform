using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.MapDefinition.Application;

namespace Ticketing.Api;

/// <summary>
/// Development-only recovery for legacy published offline shows that predate immutable map snapshots.
/// </summary>
public static class PublishedShowMapBackfill
{
    public static async Task RunAsync(
        CatalogDbContext catalog,
        VenueMapService venueMaps,
        IMapVersionReader mapVersions,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var events = await catalog.Events
            .AsSplitQuery()
            .Include(e => e.Shows).ThenInclude(show => show.TicketTypes)
            .Where(e => e.Mode == EventMode.Offline
                && (e.Status == EventStatus.Published || e.Status == EventStatus.Completed)
                && e.VenueId != null
                && e.Shows.Any(show => show.Status != ShowStatus.Cancelled
                    && show.Status != ShowStatus.Completed
                    && show.MapVersionId == null))
            .ToListAsync(cancellationToken);

        foreach (var group in events
            .SelectMany(e => e.Shows
                .Where(show => show.Status is not (ShowStatus.Cancelled or ShowStatus.Completed)
                    && show.MapVersionId is null)
                .Select(show => (Event: e, Show: show)))
            .GroupBy(item => item.Event.VenueId!.Value))
        {
            var first = group.First().Event;
            await catalog.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE venues SET \"OrganizerId\" = {first.OrganizerId} WHERE \"Id\" = {group.Key} AND \"OrganizerId\" IS NULL AND \"OrganizationId\" = {first.OrganizationId}",
                cancellationToken);
            var version = await venueMaps.CreateMapVersionAsync(
                group.Key, first.OrganizerId, BackfillResourceId(group.Key), first.OrganizationId,
                ct: cancellationToken);
            var map = await mapVersions.GetMapAsync(version.VersionId, cancellationToken)
                ?? throw new InvalidOperationException($"Backfilled map snapshot {version.VersionId} could not be read.");

            foreach (var item in group)
            {
                var linkedSections = new HashSet<Guid>();
                foreach (var ticket in item.Show.TicketTypes.Where(ticket => ticket.SeatMapSectionId != null))
                {
                    var sectionId = ticket.SeatMapSectionId!.Value;
                    if (!linkedSections.Add(sectionId) || !map.IsTicketCapacityValid(sectionId, ticket.Capacity))
                    {
                        throw new InvalidOperationException(
                            $"Cannot backfill show {item.Show.Id}: ticket type {ticket.Id} does not match the current venue map.");
                    }
                }

                item.Show.AssignMapVersion(version.VersionId);
                logger.LogWarning(
                    "Backfilled legacy published show with current immutable venue map. Event={EventId} Show={ShowId} Venue={VenueId} MapVersion={MapVersionId}",
                    item.Event.Id, item.Show.Id, group.Key, version.VersionId);
            }

            await catalog.SaveChangesAsync(cancellationToken);
        }
    }

    private static Guid BackfillResourceId(Guid venueId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"ticketing-dev-published-map-backfill:{venueId:N}"));
        return new Guid(bytes.AsSpan(0, 16));
    }
}
