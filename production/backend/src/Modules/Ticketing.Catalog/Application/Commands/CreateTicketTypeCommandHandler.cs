using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Creates a ticket type while holding the same event/venue locks used by
/// map assignment and publish. Reserved capacity is a hard sellable cap: a
/// section-backed ticket must reserve every active seat in that section.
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
                    var existing = show.TicketTypes.FirstOrDefault(t => t.Id == clientId);
                    if (existing is not null)
                    {
                        if (!MatchesCreateRequest(existing, command))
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

                if (command.SeatMapSectionId is { } existingSection
                    && show.TicketTypes.Any(t => t.SeatMapSectionId == existingSection))
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "A show can only have one ticket type per seat-map section.");

                if (command.SeatMapSectionId is { } sectionId)
                {
                    if (current.VenueId is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "An online event cannot use a venue seat-map section.");
                    if (show.MapVersionId is not { } mapVersionId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Show chưa được gán map version; hãy đồng bộ sơ đồ trước khi tạo hạng vé.");

                    var map = await _mapVersions.GetMapAsync(mapVersionId, ct);
                    if (map is null || map.VenueId != current.VenueId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Map version không hợp lệ hoặc không thuộc venue của event.");

                    var sectionCapacity = map.GetSectionCapacity(sectionId);
                    if (sectionCapacity is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Seat map section does not exist in the selected map.");
                    if (!map.IsTicketCapacityValid(sectionId, command.Capacity))
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                            $"Ticket type capacity ({command.Capacity}) không hợp lệ với sức chứa section ({sectionCapacity.Value}).");
                }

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
                        id: requestedTicketId).Id;
                }
                catch (ArgumentException ex)
                {
                    throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, ex.Message);
                }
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

    private static bool MatchesCreateRequest(TicketType existing, CreateTicketTypeCommand command) =>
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
        && SameInstant(existing.SaleEndAt, command.SaleEndAt);

    private static bool SameInstant(DateTime left, DateTime right) =>
        Math.Abs((left.ToUniversalTime() - right.ToUniversalTime()).Ticks) < 10;
}
