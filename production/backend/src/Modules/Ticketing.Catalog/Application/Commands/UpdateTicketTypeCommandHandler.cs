using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

public sealed record UpdateTicketTypeCommand(
    Guid TicketTypeId,
    Guid OrganizerId,
    Guid? SeatMapSectionId,
    bool SeatMapSectionSpecified,
    int? Capacity,
    Guid OrganizationId = default,
    int? ExpectedRevision = null);

/// <summary>
/// Updates a ticket's section/capacity under the same event/venue lock as
/// assignment and publish. A section-backed capacity is a hard sellable cap.
/// </summary>
public sealed class UpdateTicketTypeCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IMapVersionReader _mapVersions;
    private readonly ILogger<UpdateTicketTypeCommandHandler> _logger;

    public UpdateTicketTypeCommandHandler(
        ICatalogRepository repository,
        IMapVersionReader mapVersions,
        ILogger<UpdateTicketTypeCommandHandler> logger)
    {
        _repository = repository;
        _mapVersions = mapVersions;
        _logger = logger;
    }

    public async Task<TicketType> HandleAsync(UpdateTicketTypeCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var initial = await _repository.GetEventByTicketTypeIdAsync(command.TicketTypeId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for ticket type {command.TicketTypeId} not found.");
        EnsureOwnership(initial, command.OrganizerId, command.OrganizationId);

        await _repository.CommitEventAsync(
            initial.Id,
            initial.VenueId,
            async current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for ticket type {command.TicketTypeId} not found.");
                EnsureOwnership(current, command.OrganizerId, command.OrganizationId);
                if (current.Status is not (Domain.Enums.EventStatus.Draft or Domain.Enums.EventStatus.PendingReview))
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable,
                        "Chỉ chỉnh được liên kết khu vực/capacity khi sự kiện còn nháp hoặc chờ duyệt.");

                var ticketType = current.Shows.SelectMany(s => s.TicketTypes)
                    .FirstOrDefault(t => t.Id == command.TicketTypeId)
                    ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Ticket type {command.TicketTypeId} not found.");
                if (command.ExpectedRevision is not { } expectedRevision)
                {
                    throw new ConflictException(
                        BusinessErrorCodes.MapVersionConflict,
                        "Thiếu expectedRevision; hãy tải lại hạng vé trước khi thay đổi.");
                }
                if (ticketType.Revision != expectedRevision)
                {
                    throw new ConflictException(
                        BusinessErrorCodes.MapVersionConflict,
                        "Hạng vé đã được cập nhật bởi người khác; hãy tải lại trước khi thay đổi.");
                }
                var show = current.Shows.First(s => s.TicketTypes.Any(t => t.Id == ticketType.Id));
                if (show.Status is Domain.Enums.ShowStatus.Cancelled or Domain.Enums.ShowStatus.Completed)
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Closed show cannot mutate ticket types.");

                var targetSectionId = command.SeatMapSectionSpecified ? command.SeatMapSectionId : ticketType.SeatMapSectionId;
                var targetCapacity = command.Capacity ?? ticketType.Capacity;
                if (targetCapacity <= 0)
                    throw new ValidationException(BusinessErrorCodes.ValidationError,
                        "Ticket type capacity must be greater than zero.");

                if (targetSectionId is { } sectionId)
                {
                    if (current.VenueId is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Event online không thể dùng section thuộc venue.");
                    if (show.MapVersionId is not { } mapVersionId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Show chưa được gán map version; hãy đồng bộ sơ đồ trước khi cập nhật ticket.");
                    if (show.TicketTypes.Any(t => t.Id != ticketType.Id && t.SeatMapSectionId == sectionId))
                        throw new ConflictException(BusinessErrorCodes.ShowNotEditable,
                            "A show can only have one ticket type per seat-map section.");

                    var map = await _mapVersions.GetMapAsync(mapVersionId, ct);
                    if (map is null || map.VenueId != current.VenueId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            $"Map version không hợp lệ hoặc không thuộc venue của event.");
                    var sectionCapacity = map.GetSectionCapacity(sectionId);
                    if (sectionCapacity is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            $"Khu vực {sectionId} không tồn tại trong map version của show.");
                    if (!map.IsTicketCapacityValid(sectionId, targetCapacity))
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                            $"Ticket type capacity ({targetCapacity}) không hợp lệ với sức chứa section ({sectionCapacity.Value}).");
                }

                try
                {
                    if (command.SeatMapSectionSpecified)
                        ticketType.RelinkSeatMap(command.SeatMapSectionId);
                    if (command.Capacity is { } capacity && capacity != ticketType.Capacity)
                        ticketType.SetCapacityBeforePublish(capacity);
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

        var savedEvent = await _repository.GetEventByTicketTypeIdAsync(command.TicketTypeId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for ticket type {command.TicketTypeId} not found.");
        var saved = savedEvent.Shows.SelectMany(s => s.TicketTypes)
            .FirstOrDefault(t => t.Id == command.TicketTypeId)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Ticket type {command.TicketTypeId} not found.");
        _logger.LogInformation(
            "Catalog ticket type {TicketTypeId} updated: seatMapSection={SectionId}, capacity={Capacity}.",
            saved.Id, saved.SeatMapSectionId?.ToString() ?? "GA", saved.Capacity);
        return saved;
    }

    private static void EnsureOwnership(Event aggregate, Guid organizerId, Guid organizationId)
    {
        if (aggregate.OrganizerId != organizerId || aggregate.OrganizationId != organizationId)
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
    }
}
