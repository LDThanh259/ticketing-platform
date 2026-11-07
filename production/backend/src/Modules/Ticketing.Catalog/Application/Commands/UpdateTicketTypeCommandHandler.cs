using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.MapDefinition;

namespace Ticketing.Catalog.Application.Commands;

public sealed record UpdateTicketTypeCommand(
    Guid TicketTypeId,
    Guid OrganizerId,
    Guid? SeatMapSectionId,
    bool SeatMapSectionSpecified,
    int? Capacity,
    Guid OrganizationId = default,
    int? ExpectedRevision = null,
    IReadOnlyList<Guid>? SeatDefinitionIds = null,
    bool SeatDefinitionIdsSpecified = false,
    string? Name = null,
    decimal? Price = null,
    int? MinPerOrder = null,
    int? MaxPerOrder = null,
    string? Description = null,
    bool DescriptionSpecified = false,
    Guid? ImageMediaId = null,
    bool ImageMediaIdSpecified = false,
    DateTime? SaleStartAt = null,
    DateTime? SaleEndAt = null,
    TicketSalesMode? SalesMode = null,
    int? PlannedCapacity = null);

/// <summary>
/// Updates a draft ticket's details or a draft/pending ticket's map allocation
/// under the same event/venue lock as assignment and publish.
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
                if (command.SalesMode.HasValue && !Enum.IsDefined(typeof(TicketSalesMode), command.SalesMode.Value))
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Invalid ticket sales mode: {command.SalesMode.Value}.");
                if (command.PlannedCapacity is < 0)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, "Ticket planned capacity cannot be negative.");
                if (current.Status == Domain.Enums.EventStatus.PendingReview && command.SalesMode == TicketSalesMode.Unconfigured)
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Cannot unconfigure a ticket type while event is pending review.");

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

                var nextName = command.Name ?? ticketType.Name;
                var nextPrice = command.Price ?? ticketType.Price;
                var nextMinPerOrder = command.MinPerOrder ?? ticketType.MinPerOrder;
                var nextMaxPerOrder = command.MaxPerOrder ?? ticketType.MaxPerOrder;
                var nextDescription = command.DescriptionSpecified ? command.Description : ticketType.Description;
                var nextImageMediaId = command.ImageMediaIdSpecified ? command.ImageMediaId : ticketType.ImageMediaId;
                var nextSaleStartAt = command.SaleStartAt ?? ticketType.SaleStartAt;
                var nextSaleEndAt = command.SaleEndAt ?? ticketType.SaleEndAt;
                var detailsSpecified = command.Name is not null
                    || command.Price is not null
                    || command.MinPerOrder is not null
                    || command.MaxPerOrder is not null
                    || command.DescriptionSpecified
                    || command.ImageMediaIdSpecified
                    || command.SaleStartAt is not null
                    || command.SaleEndAt is not null;
                var ticketDetailsChanged = detailsSpecified && (
                    nextName.Trim() != ticketType.Name
                    || nextPrice != ticketType.Price
                    || nextMinPerOrder != ticketType.MinPerOrder
                    || nextMaxPerOrder != ticketType.MaxPerOrder
                    || nextDescription != ticketType.Description
                    || nextImageMediaId != ticketType.ImageMediaId
                    || nextSaleStartAt.ToUniversalTime() != ticketType.SaleStartAt
                    || nextSaleEndAt.ToUniversalTime() != ticketType.SaleEndAt);
                if (ticketDetailsChanged && current.Status != Domain.Enums.EventStatus.Draft)
                    throw new ConflictException(BusinessErrorCodes.ShowNotEditable,
                        "Thông tin chi tiết của hạng vé chỉ được chỉnh sửa khi sự kiện còn nháp.");

                var targetSectionId = command.SeatMapSectionSpecified ? command.SeatMapSectionId : ticketType.SeatMapSectionId;
                var targetCapacity = command.Capacity
                    ?? (command.SeatDefinitionIdsSpecified && command.SeatDefinitionIds is { Count: > 0 }
                        ? command.SeatDefinitionIds.Count
                        : ticketType.Capacity);
                if (targetCapacity <= 0)
                    throw new ValidationException(BusinessErrorCodes.ValidationError,
                        "Ticket type capacity must be greater than zero.");

                var targetSeatDefinitionIds = Array.Empty<Guid>();
                if (targetSectionId is { } sectionId)
                {
                    if (current.VenueId is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Event online không thể dùng section thuộc venue.");
                    if (show.MapVersionId is not { } mapVersionId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            "Show chưa được gán map version; hãy đồng bộ sơ đồ trước khi cập nhật ticket.");
                    var map = await _mapVersions.GetMapAsync(mapVersionId, ct);
                    if (map is null || map.VenueId != current.VenueId)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            $"Map version không hợp lệ hoặc không thuộc venue của event.");
                    var layout = map.GetSectionLayout(sectionId);
                    if (layout is null)
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                            $"Khu vực {sectionId} không tồn tại trong map version của show.");

                    if (layout.Type == MapSectionType.Seated)
                    {
                        targetSeatDefinitionIds = command.SeatDefinitionIdsSpecified
                            ? command.SeatDefinitionIds?.ToArray() ?? []
                            : targetSectionId == ticketType.SeatMapSectionId && ticketType.SeatAllocations.Count > 0
                                ? ticketType.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToArray()
                                : layout.Seats.Select(seat => seat.SeatDefinitionId).ToArray();
                    }
                    else if (command.SeatDefinitionIdsSpecified && command.SeatDefinitionIds is { Count: > 0 })
                    {
                        throw new ValidationException(BusinessErrorCodes.ValidationError,
                            "GA ticket types cannot allocate individual seats.");
                    }

                    if (!map.IsTicketCapacityValid(sectionId, targetCapacity,
                            layout.Type == MapSectionType.Seated ? targetSeatDefinitionIds : null))
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                            "Ticket type capacity must match its allocated seats and stay within the map section capacity.");

                    var showAllocations = show.TicketTypes
                        .Where(existing => existing.Id != ticketType.Id
                            && existing.Status is not Domain.Enums.TicketTypeStatus.Closed)
                        .Select(existing =>
                        {
                            var existingSeatIds = existing.SeatAllocations
                                .Select(allocation => allocation.SeatDefinitionId).ToArray();
                            return new ShowTicketAllocation(
                                existing.SeatMapSectionId,
                                existing.Capacity,
                                existingSeatIds.Length == 0 ? null : existingSeatIds);
                        })
                        .Append(new ShowTicketAllocation(
                            targetSectionId,
                            targetCapacity,
                            layout.Type == MapSectionType.Seated ? targetSeatDefinitionIds : null));
                    if (!map.AreShowTicketAllocationsValid(showAllocations))
                        throw new ValidationException(BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                            "Ticket types must use distinct seats and their combined capacity must fit each map section.");
                }
                else if (command.SeatDefinitionIdsSpecified && command.SeatDefinitionIds is { Count: > 0 })
                    throw new ValidationException(BusinessErrorCodes.ValidationError,
                        "Ticket types without a map section cannot allocate individual seats.");

                try
                {
                    if (command.SalesMode.HasValue)
                    {
                        ticketType.ConfigureSalesMode(command.SalesMode.Value, targetSectionId, command.PlannedCapacity);
                    }
                    else
                    {
                        if (command.SeatMapSectionSpecified)
                            ticketType.RelinkSeatMap(command.SeatMapSectionId);
                        if (command.PlannedCapacity.HasValue)
                            ticketType.SetPlannedCapacity(command.PlannedCapacity.Value);
                    }

                    if (command.SeatMapSectionSpecified || command.SeatDefinitionIdsSpecified)
                        ticketType.ReplaceSeatAllocations(targetSeatDefinitionIds);
                    if (targetCapacity != ticketType.Capacity)
                        ticketType.SetCapacityBeforePublish(targetCapacity);
                    if (ticketDetailsChanged)
                        ticketType.UpdateDetailsBeforePublish(
                            nextName,
                            nextPrice,
                            nextMinPerOrder,
                            nextMaxPerOrder,
                            nextDescription,
                            nextImageMediaId,
                            nextSaleStartAt,
                            nextSaleEndAt);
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
