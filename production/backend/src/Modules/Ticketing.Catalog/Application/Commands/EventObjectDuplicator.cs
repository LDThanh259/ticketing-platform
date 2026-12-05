using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>Catalog's implementation of the shared object duplication endpoint.</summary>
public sealed class EventObjectDuplicator : IObjectDuplicator
{
    private readonly ICatalogRepository _repository;
    private readonly ShowMapService? _showMapService;

    public EventObjectDuplicator(ICatalogRepository repository, ShowMapService? showMapService = null)
    {
        _repository = repository;
        _showMapService = showMapService;
    }

    public string ObjectType => "events";
    public string RequiredPermission => "catalog.events.create";

    public async Task<Guid> DuplicateAsync(
        Guid sourceId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var source = await _repository.GetEventForOrganizerAsync(
            sourceId, actorId, organizationId, cancellationToken)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {sourceId} not found.");

        var duplicate = source.DuplicateDraft();
        if (source.VenueId is { } venueId)
        {
            for (var i = 0; i < source.Shows.Count; i++)
            {
                var sourceShow = source.Shows[i];
                var targetShow = duplicate.Shows[i];
                var map = _showMapService is null
                    ? null
                    : await _showMapService.GetAsync(sourceShow.Id, cancellationToken);
                if (map is null) continue;
                _showMapService!.CopyForDuplicate(map, targetShow.Id, venueId);
                await _showMapService.EnsureLegacySnapshotAsync(targetShow, duplicate.Id, map.Map,
                    actorId, organizationId, cancellationToken);
            }
        }
        await _repository.AddEventAsync(duplicate, cancellationToken);
        return duplicate.Id;
    }
}
