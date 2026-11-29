using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Creates a ticket type while holding the same event/venue locks used by
/// map assignment and publish. Reserved capacity matches the seats allocated
/// to the ticket type.
/// </summary>
public sealed class CreateTicketTypeCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IMapVersionReader _mapVersions;
    private readonly IMediaReader _mediaReader;
    private readonly ILogger<CreateTicketTypeCommandHandler> _logger;

    public CreateTicketTypeCommandHandler(
        ICatalogRepository repository,
        IMapVersionReader mapVersions,
        IMediaReader mediaReader,
        ILogger<CreateTicketTypeCommandHandler> logger)
    {
        _repository = repository;
        _mapVersions = mapVersions;
        _mediaReader = mediaReader;
        _logger = logger;
    }

    public async Task<TicketType> HandleAsync(CreateTicketTypeCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        // The first read only resolves the aggregate and venue for the lock.
        // All authorization and business validation is repeated on the locked
        // aggregate below, so a concurrent submit/assign cannot be bypassed.
        var initial = await _repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for show {command.ShowId} not found.");
        EnsureOwnership(initial, command.OrganizerId, command.OrganizationId);

        var requestedTicketId = command.ClientId is { } requestedClientId && requestedClientId != Guid.Empty
            ? requestedClientId
            : (Guid?)null;
        if (requestedTicketId is { } existingTicketId)
        {
            var existingShowId = await _repository.GetShowIdForTicketTypeAsync(existingTicketId, ct);
            if (existingShowId is { } ownerShowId
                && ownerShowId != command.ShowId)
            {
                throw new ConflictException(
                    BusinessErrorCodes.EventNotEditable,
                    "Client ticket id is already in use for another show.");
            }
        }

        Guid ticketTypeId = Guid.Empty;
        Guid[] seatDefinitionIds = [];
        var imageToAttach = command.ImageMediaId;
        await _repository.CommitEventAsync(
            initial.Id,
            initial.VenueId,
            async current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for show {command.ShowId} not found.");
                EnsureOwnership(current, command.OrganizerId, command.OrganizationId);

                var show = current.Shows.FirstOrDefault(s => s.Id == command.ShowId)
                    ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");
                if (show.Status is Domain.Enums.ShowStatus.Cancelled or Domain.Enums.ShowStatus.Completed)
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Closed show cannot receive new ticket types.");

                // Replay matching happens before the status check: a lost response
                // can be retried after the first request has published the event.
                if (requestedTicketId is { } clientId)
                {
                    // Repeat the global ID check under the event lock. A competing
                    // request may have committed to another show since preflight.
                    var ownerShowId = await _repository.GetShowIdForTicketTypeAsync(clientId, ct);
                    if (ownerShowId.HasValue && ownerShowId.Value != show.Id)
                        throw new ConflictException(BusinessErrorCodes.EventNotEditable,
                            "Client ticket id is already in use for another show.");
                    var existing = show.TicketTypes.FirstOrDefault(t => t.Id == clientId);
                    if (existing is not null)
                    {
                        if (!await MatchesCreateRequestAsync(existing, command, current, show, ct))
                            throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Client ticket id is already in use with a different request.");
                        if (imageToAttach is { } replayImageMediaId)
                        {
                            if (!await _mediaReader.ExistsImageAsync(
                                    replayImageMediaId, "Catalog", command.OrganizerId, command.OrganizationId,
                                    ownerEntityId: current.Id, cancellationToken: ct))
                                throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Ticket image is no longer available for this event.");
                        }
                        ticketTypeId = existing.Id;
                        return;
                    }
                }

                if (current.Status != Domain.Enums.EventStatus.Draft)
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Ticket types can only be added while the event is Draft.");
                if (command.SalesMode.HasValue && !Enum.IsDefined(typeof(Domain.Enums.TicketSalesMode), command.SalesMode.Value))
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Invalid ticket sales mode: {command.SalesMode.Value}.");
                if (command.PlannedCapacity is < 0)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, "Ticket planned capacity cannot be negative.");
                if (command.Capacity <= 0)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, "Ticket type capacity must be greater than zero.");

                var minorUnitDigits = CurrencyCatalog.MinorUnitDigits(current.Currency);
                if (command.Price < 0
                    || decimal.Round(command.Price, minorUnitDigits, MidpointRounding.ToZero) != command.Price)
                    throw new ValidationException(
                        BusinessErrorCodes.ValidationError,
                        $"Ticket price must use no more than {minorUnitDigits} decimal place(s) for {current.Currency}.");

                if (imageToAttach is { } imageMediaId
                    && !await _mediaReader.ExistsImageAsync(
                        imageMediaId, "Catalog", command.OrganizerId, command.OrganizationId,
                        ownerEntityId: current.Id, cancellationToken: ct))
                {
                    throw new ValidationException(
                        BusinessErrorCodes.MediaBannerNotFound,
                        $"Ticket type image media {imageMediaId} does not exist or is not ready.");
                }

                if (command.SeatMapSectionId is { } sectionId)
                {
                    if (current.VenueId is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "An online event cannot use a venue seat-map section.");
                    var map = await _repository.GetShowMapAsync(command.ShowId, ct);
                    if (map is null || map.VenueId != current.VenueId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Show chưa có map riêng hợp lệ; hãy khởi tạo/đồng bộ sơ đồ trước khi tạo hạng vé.");

                    var layout = map.GetSectionLayout(sectionId);
                    if (layout is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Seat map section does not exist in the selected map.");

                    if (layout.Type == MapSectionType.Seated)
                    {
                        seatDefinitionIds = command.SeatDefinitionIds?.ToArray()
                            ?? layout.Seats.Select(seat => seat.SeatDefinitionId).ToArray();
                    }
                    else if (command.SeatDefinitionIds is { Count: > 0 })
                    {
                        throw new ValidationException(BusinessErrorCodes.ValidationError,
                            "GA ticket types cannot allocate individual seats.");
                    }

                    if (!map.IsTicketCapacityValid(sectionId, command.Capacity,
                            layout.Type == MapSectionType.Seated ? seatDefinitionIds : null))
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                            $"Ticket type capacity ({command.Capacity}) must match its allocated seats and stay within the map section capacity.");

                    var showAllocations = show.TicketTypes
                        .Where(ticket => ticket.Status is not Domain.Enums.TicketTypeStatus.Closed)
                        .Select(ticket =>
                        {
                            var existingSeatIds = ticket.SeatAllocations
                                .Select(allocation => allocation.SeatDefinitionId).ToArray();
                            return new ShowTicketAllocation(
                                ticket.SeatMapSectionId,
                                ticket.Capacity,
                                existingSeatIds.Length == 0 ? null : existingSeatIds);
                        })
                        .Append(new ShowTicketAllocation(
                            command.SeatMapSectionId,
                            command.Capacity,
                            layout.Type == MapSectionType.Seated ? seatDefinitionIds : null));
                    if (!map.AreShowTicketAllocationsValid(showAllocations))
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                            "Ticket types must use distinct seats and their combined capacity must fit each map section.");
                }
                else if (command.SeatDefinitionIds is { Count: > 0 })
                    throw new ValidationException(BusinessErrorCodes.ValidationError,
                        "Ticket types without a map section cannot allocate individual seats.");

                try
                {
                    ticketTypeId = show.AddTicketType(
                        command.SeatMapSectionId,
                        command.Name,
                        command.Price,
                        command.Capacity,
                        command.MinPerOrder,
                        command.MaxPerOrder,
                        command.Description,
                        command.ImageMediaId,
                        command.SaleStartAt,
                        command.SaleEndAt,
                        id: requestedTicketId,
                        salesMode: command.SalesMode,
                        plannedCapacity: command.PlannedCapacity).Id;
                    show.TicketTypes.First(ticket => ticket.Id == ticketTypeId)
                        .ReplaceSeatAllocations(seatDefinitionIds, incrementRevision: false);
                }
                catch (ArgumentException ex)
                {
                    throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, ex.Message);
                }
                show.IncrementConfigRevision();
            },
            (_, _, _) => Task.CompletedTask,
            ct);

        if (imageToAttach is { } imageId)
        {
            await _mediaReader.AttachOwnerAsync(
                imageId,
                "Catalog",
                initial.Id,
                command.OrganizerId,
                command.OrganizationId,
                ct);
        }

        var saved = await _repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for show {command.ShowId} not found.");
        var result = saved.Shows.FirstOrDefault(s => s.Id == command.ShowId)?.TicketTypes
            .FirstOrDefault(t => t.Id == ticketTypeId)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Ticket type {ticketTypeId} not found.");
        _logger.LogInformation(
            "Catalog ticket type {TicketTypeId} created for show {ShowId} (seatMapSection={SectionId}).",
            result.Id, saved.Id, command.SeatMapSectionId?.ToString() ?? "GA");
        return result;
    }

    private static void EnsureOwnership(Event aggregate, Guid organizerId, Guid organizationId)
    {
        if (aggregate.OrganizerId != organizerId || aggregate.OrganizationId != organizationId)
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
    }

    private async Task<bool> MatchesCreateRequestAsync(
        TicketType existing,
        CreateTicketTypeCommand command,
        Event aggregate,
        Show show,
        CancellationToken ct)
    {
        if (!MatchesCreateRequestFields(existing, command)) return false;

        var existingSeatIds = existing.SeatAllocations
            .Select(allocation => allocation.SeatDefinitionId).Order().ToArray();
        if (command.SeatMapSectionId is null)
            return existingSeatIds.Length == 0 && command.SeatDefinitionIds is not { Count: > 0 };

        // Before per-seat allocations existed, a section-backed ticket implicitly
        // owned the complete section. Preserve those retries when both sides omit IDs.
        if (command.SeatDefinitionIds is null && existingSeatIds.Length == 0) return true;
        if (command.SeatDefinitionIds is not null && existingSeatIds.Length > 0)
            return existingSeatIds.SequenceEqual(command.SeatDefinitionIds.Order());

        if (aggregate.VenueId is null) return false;
        var map = await _repository.GetShowMapAsync(show.Id, ct);
        if (map is null || map.VenueId != aggregate.VenueId) return false;
        var layout = map.GetSectionLayout(command.SeatMapSectionId.Value);
        if (layout is null) return false;

        var defaultSeatIds = layout.Type == MapSectionType.Seated
            ? layout.Seats.Select(seat => seat.SeatDefinitionId).Order().ToArray()
            : [];
        var requestedSeatIds = (command.SeatDefinitionIds ?? defaultSeatIds).Order();
        var allocatedSeatIds = existingSeatIds.Length > 0 ? existingSeatIds : defaultSeatIds;
        return allocatedSeatIds.SequenceEqual(requestedSeatIds);
    }

    private static bool MatchesCreateRequestFields(TicketType existing, CreateTicketTypeCommand command) =>
        existing.ShowId == command.ShowId
        && existing.SeatMapSectionId == command.SeatMapSectionId
        && string.Equals(existing.Name, command.Name?.Trim(), StringComparison.Ordinal)
        && existing.Price == command.Price
        && existing.Capacity == command.Capacity
        && existing.MinPerOrder == command.MinPerOrder
        && existing.MaxPerOrder == command.MaxPerOrder
        && existing.Description == command.Description
        && existing.ImageMediaId == command.ImageMediaId
        && SameInstant(existing.SaleStartAt, command.SaleStartAt)
        && SameInstant(existing.SaleEndAt, command.SaleEndAt)
        && existing.SalesMode == (command.SalesMode ?? (command.SeatMapSectionId.HasValue ? Domain.Enums.TicketSalesMode.Mapped : Domain.Enums.TicketSalesMode.GeneralAdmission))
        && existing.PlannedCapacity == (command.PlannedCapacity ?? command.Capacity);

    private static bool SameInstant(DateTime left, DateTime right) =>
        Math.Abs((left.ToUniversalTime() - right.ToUniversalTime()).Ticks) < 10;
}
