using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Đóng bán sớm một TicketType — Inventory dừng nhận giữ chỗ mới.
/// Ghi TicketTypeClosedIntegrationEvent vào Outbox.
/// Ownership: Event chứa TicketType phải thuộc organizer hiện tại.
/// </summary>
public sealed class CloseTicketTypeCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly ILogger<CloseTicketTypeCommandHandler> _logger;

    public CloseTicketTypeCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        ILogger<CloseTicketTypeCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _logger = logger;
    }

    public async Task<TicketType> HandleAsync(CloseTicketTypeCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventByTicketTypeIdAsync(command.TicketTypeId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for ticket type {command.TicketTypeId} not found.");

        if (eventAggregate.OrganizerId != command.OrganizerId || (command.OrganizationId != default && eventAggregate.OrganizationId != command.OrganizationId))
        {
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
        }

        var ticketType = eventAggregate.Shows
            .SelectMany(s => s.TicketTypes)
            .FirstOrDefault(t => t.Id == command.TicketTypeId)
            ?? throw new NotFoundException(BusinessErrorCodes.TicketTypeNotFound, $"Ticket type {command.TicketTypeId} not found.");

        ticketType.Close();
        await _repository.SaveChangesAsync(ct);

        await _outbox.WriteAsync(
            "tickettype",
            ticketType.Id.ToString(),
            CatalogEventTypes.TicketTypeClosed,
            new TicketTypeClosedIntegrationEvent(ticketType.Id, ticketType.ShowId, DateTimeOffset.UtcNow),
            ct);

        _logger.LogInformation("Catalog ticket type {TicketTypeId} closed by organizer {OrganizerId}.",
            ticketType.Id, command.OrganizerId);
        return ticketType;
    }
}
