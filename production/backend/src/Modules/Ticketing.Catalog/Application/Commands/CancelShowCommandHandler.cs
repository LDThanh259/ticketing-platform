using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Hủy Show — từ Scheduled | Ongoing. Ghi ShowCancelledIntegrationEvent vào Outbox.
/// Ownership: Event chứa Show phải thuộc organizer hiện tại.
/// </summary>
public sealed class CancelShowCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly ILogger<CancelShowCommandHandler> _logger;

    public CancelShowCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        ILogger<CancelShowCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _logger = logger;
    }

    public async Task<Show> HandleAsync(CancelShowCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        // Load Event của Show qua ShowId — ownership check dựa trên Event.OrganizerId.
        var eventAggregate = await _repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for show {command.ShowId} not found.");

        if (eventAggregate.OrganizerId != command.OrganizerId || (command.OrganizationId != default && eventAggregate.OrganizationId != command.OrganizationId))
        {
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
        }

        Show? cancelledShow = null;
        await _repository.CommitEventAsync(
            eventAggregate.Id,
            eventAggregate.VenueId,
            current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");
                if (current.OrganizerId != command.OrganizerId || current.OrganizationId != command.OrganizationId)
                    throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
                var show = current.Shows.FirstOrDefault(s => s.Id == command.ShowId)
                    ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");
                try
                {
                    show.Cancel();
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, ex.Message);
                }
                cancelledShow = show;
                return Task.CompletedTask;
            },
            (_, connection, transaction) => connection is null
                ? _outbox.WriteAsync(
                    "show", command.ShowId.ToString(), CatalogEventTypes.ShowCancelled,
                    new ShowCancelledIntegrationEvent(command.ShowId, eventAggregate.Id, DateTimeOffset.UtcNow), ct)
                : _outbox.WriteAsync(
                    "show", command.ShowId.ToString(), CatalogEventTypes.ShowCancelled,
                    new ShowCancelledIntegrationEvent(command.ShowId, eventAggregate.Id, DateTimeOffset.UtcNow),
                    connection, transaction, ct),
            ct);
        var show = cancelledShow ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

        _logger.LogInformation("Catalog show {ShowId} cancelled by organizer {OrganizerId}.",
            show.Id, command.OrganizerId);
        return show;
    }
}
