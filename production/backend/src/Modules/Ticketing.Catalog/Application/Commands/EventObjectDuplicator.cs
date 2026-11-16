using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>Catalog's implementation of the shared object duplication endpoint.</summary>
public sealed class EventObjectDuplicator : IObjectDuplicator
{
    private readonly ICatalogRepository _repository;

    public EventObjectDuplicator(ICatalogRepository repository) => _repository = repository;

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
        await _repository.AddEventAsync(duplicate, cancellationToken);
        return duplicate.Id;
    }
}
