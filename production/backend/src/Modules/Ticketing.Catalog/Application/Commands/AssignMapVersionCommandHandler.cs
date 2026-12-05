using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record AssignMapVersionCommand(Guid ShowId, Guid OrganizerId, Guid MapVersionId, Guid OrganizationId = default);

public sealed class AssignMapVersionCommandHandler(
    ICatalogRepository repository,
    IMapVersionReader mapVersions,
    ShowMapService? showMaps = null)
{
    public async Task<Domain.Entities.Show> HandleAsync(AssignMapVersionCommand command, CancellationToken ct = default)
    {
        // Production resolves ShowMapService so legacy callers use the same guards,
        // map replacement and lock order as the show-owned editor endpoints.
        if (showMaps is not null)
            return await showMaps.AssignLegacySnapshotAsync(command.ShowId, command.MapVersionId,
                command.OrganizerId, command.OrganizationId, ct);

        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var aggregate = await repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        if (aggregate.OrganizerId != command.OrganizerId || aggregate.OrganizationId != command.OrganizationId)
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");

        await repository.CommitEventAsync(
            aggregate.Id,
            aggregate.VenueId,
            current => AssignOnCurrentAsync(current, command, ct),
            (_, _, _) => Task.CompletedTask,
            ct);

        var updated = await repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        return updated.Shows.FirstOrDefault(s => s.Id == command.ShowId)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
    }

    private async Task AssignOnCurrentAsync(
        Domain.Entities.Event? aggregate,
        AssignMapVersionCommand command,
        CancellationToken ct)
    {
        if (aggregate is null)
            throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        if (aggregate.OrganizerId != command.OrganizerId || aggregate.OrganizationId != command.OrganizationId)
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");
        if (aggregate.Status != Domain.Enums.EventStatus.Draft)
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Map version can only be assigned before publish.");
        if (aggregate.VenueId is null)
            throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Online events cannot use a venue map.");

        var map = await mapVersions.GetMapAsync(command.MapVersionId, ct);
        if (map is null || map.VenueId != aggregate.VenueId)
            throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Map version does not belong to the event venue.");
        var liveRevision = await mapVersions.GetLiveRevisionAsync(aggregate.VenueId.Value, ct);
        if (map.Version != liveRevision)
            throw new ConflictException(BusinessErrorCodes.MapVersionConflict,
                "Bản đồ live đã thay đổi; hãy tạo lại snapshot trước khi gán.");

        var show = aggregate.Shows.FirstOrDefault(s => s.Id == command.ShowId)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        if (show.Status is Domain.Enums.ShowStatus.Cancelled or Domain.Enums.ShowStatus.Completed)
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Closed show cannot receive a map version.");

        // A successor snapshot may retire seats or sections. Assign it first so
        // ticket allocations can then be repaired against the new snapshot; the
        // submit/review paths remain the publication gates for allocation validity.
        if (show.MapVersionId is null || show.MapVersionId == command.MapVersionId)
        {
            var linkedTickets = show.TicketTypes
                .Where(ticket => ticket.SeatMapSectionId is not null
                    && ticket.Status is not Domain.Enums.TicketTypeStatus.Closed);
            foreach (var ticket in linkedTickets)
            {
                var sectionId = ticket.SeatMapSectionId!.Value;
                var sectionCapacity = map.GetSectionCapacity(sectionId);
                if (sectionCapacity is null)
                    throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                        $"Ticket type {ticket.Id} references a section outside this map version.");
                var seatIds = ticket.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToArray();
                if (!map.IsTicketCapacityValid(sectionId, ticket.Capacity, seatIds.Length == 0 ? null : seatIds))
                    throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                        $"Ticket type {ticket.Id} capacity ({ticket.Capacity}) must match its allocated seats and stay within section capacity ({sectionCapacity.Value}).");
            }
            if (!map.AreShowTicketAllocationsValid(show.TicketTypes
                .Where(ticket => ticket.Status is not Domain.Enums.TicketTypeStatus.Closed)
                .Select(ticket =>
                {
                    var seatIds = ticket.SeatAllocations
                        .Select(allocation => allocation.SeatDefinitionId).ToArray();
                    return new ShowTicketAllocation(
                        ticket.SeatMapSectionId,
                        ticket.Capacity,
                        seatIds.Length == 0 ? null : seatIds);
                })))
                throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                    "Ticket types must use distinct seats and their combined capacity must fit each map section.");
        }

        show.AssignMapVersion(command.MapVersionId);
        await repository.MaterializeLegacyShowMapAsync(show.Id, map, ct);
    }
}
