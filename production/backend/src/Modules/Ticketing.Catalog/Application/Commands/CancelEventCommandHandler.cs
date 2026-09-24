using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Hủy Event — hợp lệ từ Draft | PendingReview | Published.
/// Ghi EventCancelledIntegrationEvent vào Outbox (consumer hiện chỉ ack; hold đã bị
/// chặn sẵn bởi IShowAccessibilityChecker nên không cần phản ứng Booking/Inventory).
/// </summary>
public sealed class CancelEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly ILogger<CancelEventCommandHandler> _logger;

    public CancelEventCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        ILogger<CancelEventCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(CancelEventCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, command.OrganizerId, command.OrganizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        Event? cancelled = null;
        await _repository.CommitEventAsync(
            eventAggregate.Id,
            eventAggregate.VenueId,
            current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventAggregate.Id} not found.");
                if (current.OrganizerId != command.OrganizerId || current.OrganizationId != command.OrganizationId)
                    throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");
                try
                {
                    current.Cancel(command.Reason);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.InvalidEventStatusTransition, ex.Message);
                }
                cancelled = current;
                return Task.CompletedTask;
            },
            (_, connection, transaction) => connection is null
                ? _outbox.WriteAsync(
                    "event",
                    eventAggregate.Id.ToString(),
                    CatalogEventTypes.EventCancelled,
                    new EventCancelledIntegrationEvent(eventAggregate.Id, command.Reason, DateTimeOffset.UtcNow),
                    ct)
                : _outbox.WriteAsync(
                    "event",
                    eventAggregate.Id.ToString(),
                    CatalogEventTypes.EventCancelled,
                    new EventCancelledIntegrationEvent(eventAggregate.Id, command.Reason, DateTimeOffset.UtcNow),
                    connection, transaction, ct),
            ct);

        var result = cancelled ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventAggregate.Id} not found.");

        _logger.LogInformation("Catalog event {EventId} cancelled by organizer {OrganizerId}.",
            eventAggregate.Id, command.OrganizerId);
        return result;
    }
}
