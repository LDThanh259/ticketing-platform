using Ticketing.Catalog.Application.Abstractions;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record AssignMapVersionCommand(Guid ShowId, Guid OrganizerId, Guid MapVersionId, Guid OrganizationId = default);

public sealed class AssignMapVersionCommandHandler(
    ICatalogRepository repository,
    IMapVersionReader mapVersions)
{
    public async Task<Domain.Entities.Show> HandleAsync(AssignMapVersionCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var aggregate = await repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        if (aggregate.OrganizerId != command.OrganizerId || (command.OrganizationId != default && aggregate.OrganizationId != command.OrganizationId))
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");
        if (aggregate.Status is not (Domain.Enums.EventStatus.Draft or Domain.Enums.EventStatus.PendingReview))
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Map version can only be assigned before publish.");
        if (aggregate.VenueId is null)
            throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Online events cannot use a venue map.");

        var versionVenueId = await mapVersions.GetVenueIdAsync(command.MapVersionId, ct);
        if (versionVenueId is null || versionVenueId != aggregate.VenueId)
            throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Map version does not belong to the event venue.");

        var show = aggregate.Shows.FirstOrDefault(s => s.Id == command.ShowId)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        show.AssignMapVersion(command.MapVersionId);
        await repository.SaveChangesAsync(ct);
        return show;
    }
}
