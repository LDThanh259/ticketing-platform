using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Hủy Event — hợp lệ từ Draft | PendingReview | Published.
/// Ghi EventCancelledIntegrationEvent vào Outbox (Booking/Inventory/Notification phản ứng).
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

        try
        {
            eventAggregate.Cancel(command.Reason);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(BusinessErrorCodes.InvalidEventStatusTransition, ex.Message);
        }

        await _repository.SaveChangesAsync(ct);

        await _outbox.WriteAsync(
            "event",
            eventAggregate.Id.ToString(),
            CatalogEventTypes.EventCancelled,
            new EventCancelledIntegrationEvent(eventAggregate.Id, command.Reason, DateTimeOffset.UtcNow),
            ct);

        _logger.LogInformation("Catalog event {EventId} cancelled by organizer {OrganizerId}.",
            eventAggregate.Id, command.OrganizerId);
        return eventAggregate;
    }
}
