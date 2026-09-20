using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Infrastructure.Services;

public sealed class PublicCatalogEventReader : IPublicCatalogEventReader
{
    private readonly ICatalogRepository _repository;

    public PublicCatalogEventReader(ICatalogRepository repository) => _repository = repository;

    public async Task<bool> IsPublicAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var eventAggregate = await _repository.GetEventByIdAsync(eventId, cancellationToken);
        return eventAggregate is not null
            && eventAggregate.Status is EventStatus.Published or EventStatus.Completed;
    }
}
