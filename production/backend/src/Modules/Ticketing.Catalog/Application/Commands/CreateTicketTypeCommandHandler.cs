using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Tạo TicketType cho Show — chỉ khi Event còn Draft và thuộc organizer hiện tại.
/// <para>
/// - SeatMapSectionId null = GA.
/// - SeatMapSectionId có giá trị = Reserved Seating: validate capacity không vượt quá
///   số ghế thực tế của section (qua ISeatMapReader — read-only, không JOIN trực tiếp).
/// - Capacity IMMUTABLE sau khi tạo — không có command sửa capacity.
/// </para>
/// </summary>
public sealed class CreateTicketTypeCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly ISeatMapReader _seatMapReader;
    private readonly IMediaReader _mediaReader;
    private readonly ILogger<CreateTicketTypeCommandHandler> _logger;

    public CreateTicketTypeCommandHandler(
        ICatalogRepository repository,
        ISeatMapReader seatMapReader,
        IMediaReader mediaReader,
        ILogger<CreateTicketTypeCommandHandler> logger)
    {
        _repository = repository;
        _seatMapReader = seatMapReader;
        _mediaReader = mediaReader;
        _logger = logger;
    }

    public async Task<TicketType> HandleAsync(CreateTicketTypeCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventByShowIdAsync(command.ShowId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for show {command.ShowId} not found.");

        if (eventAggregate.OrganizerId != command.OrganizerId || (command.OrganizationId != default && eventAggregate.OrganizationId != command.OrganizationId))
        {
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
        }

        var show = eventAggregate.Shows.FirstOrDefault(s => s.Id == command.ShowId)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

        if (command.ClientId is { } clientId && clientId != Guid.Empty)
        {
            var existing = show.TicketTypes.FirstOrDefault(t => t.Id == clientId);
            if (existing is not null)
            {
                if (existing.ImageMediaId != command.ImageMediaId)
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Client ticket id is already in use with different media.");
                if (command.ImageMediaId is { } replayImageMediaId)
                {
                    if (!await _mediaReader.ExistsImageAsync(
                            replayImageMediaId, "Catalog", command.OrganizerId, command.OrganizationId,
                            ownerEntityId: eventAggregate.Id, cancellationToken: ct))
                        throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Ticket image is no longer available for this event.");
                    await _mediaReader.AttachOwnerAsync(
                        replayImageMediaId, "Catalog", eventAggregate.Id, command.OrganizerId, command.OrganizationId, ct);
                }
                return existing;
            }
        }

        if (eventAggregate.Status != Domain.Enums.EventStatus.Draft)
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Ticket types can only be added while the event is Draft.");

        if (command.ImageMediaId is { } imageMediaId)
        {
            if (!await _mediaReader.ExistsImageAsync(
                    imageMediaId,
                    "Catalog",
                    command.OrganizerId,
                    command.OrganizationId,
                    ownerEntityId: eventAggregate.Id,
                    cancellationToken: ct))
            {
                throw new ValidationException(
                    BusinessErrorCodes.MediaBannerNotFound,
                    $"Ticket type image media {imageMediaId} does not exist or is not ready.");
            }
        }

        if (command.SeatMapSectionId is { } existingSection && show.TicketTypes.Any(t => t.SeatMapSectionId == existingSection))
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "A show can only have one ticket type per seat-map section.");

        // Reserved Seating: validate capacity theo section capacity của MapDefinition.
        if (command.SeatMapSectionId is { } sectionId)
        {
            var sectionVenueId = await _seatMapReader.GetSectionVenueIdAsync(sectionId, ct);
            if (eventAggregate.VenueId is not null && sectionVenueId != eventAggregate.VenueId)
                throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                    $"Seat map section {sectionId} does not belong to the event venue.");
            if (eventAggregate.VenueId is null && sectionVenueId is not null)
                throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                    "An online event cannot use a venue seat-map section.");

            var sectionCapacity = await _seatMapReader.GetSectionCapacityAsync(sectionId, ct);
            if (sectionCapacity is null)
            {
                throw new ValidationException(
                    BusinessErrorCodes.SeatMapSectionNotFound,
                    $"Seat map section {sectionId} does not exist or has no published capacity.");
            }

            if (command.Capacity > sectionCapacity.Value)
            {
                throw new ValidationException(
                    BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                    $"Ticket type capacity ({command.Capacity}) exceeds section capacity ({sectionCapacity.Value}).");
            }
        }

        TicketType ticketType;
        try
        {
            ticketType = show.AddTicketType(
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
                id: command.ClientId);
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, ex.Message);
        }

        await _repository.SaveChangesAsync(ct);
        if (command.ImageMediaId is { } imageId)
        {
            await _mediaReader.AttachOwnerAsync(
                imageId,
                "Catalog",
                eventAggregate.Id,
                command.OrganizerId,
                command.OrganizationId,
                ct);
        }
        _logger.LogInformation(
            "Catalog ticket type {TicketTypeId} created for show {ShowId} (seatMapSection={SectionId}).",
            ticketType.Id, show.Id, command.SeatMapSectionId?.ToString() ?? "GA");
        return ticketType;
    }
}
