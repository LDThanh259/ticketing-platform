using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Queries;

/// <summary>
/// Truy vấn cho Organizer: trả Event của chính mình (mọi trạng thái).
/// </summary>
public sealed class OrganizerEventQueries
{
    private readonly ICatalogRepository _repository;

    public OrganizerEventQueries(ICatalogRepository repository) => _repository = repository;

    public async Task<List<EventDto>> GetMyEventsAsync(Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        var events = await _repository.GetEventsForOrganizerAsync(organizerId, organizationId, ct);
        return events.Select(e => e.ToDto()).ToList();
    }

    public async Task<EventDto> GetMyEventAsync(Guid eventId, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        var eventAggregate = await _repository.GetEventForOrganizerAsync(eventId, organizerId, organizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventId} not found.");

        return eventAggregate.ToDto();
    }

    public async Task<List<EventDto>> GetAdminEventsAsync(CancellationToken ct = default)
    {
        var events = await _repository.GetAllEventsForAdminAsync(ct);
        return events.Select(e => e.ToDto()).ToList();
    }

    public async Task<EventDto> GetAdminEventAsync(Guid eventId, CancellationToken ct = default)
    {
        var eventAggregate = await _repository.GetEventByIdAsync(eventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventId} not found.");
        return eventAggregate.ToDto();
    }
}
