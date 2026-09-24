using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Cập nhật liên kết khu vực sơ đồ ghế (và/hoặc capacity) của một TicketType
/// khi sự kiện CHƯA xuất bản — phục vụ luồng "liên kết khu vực ↔ hạng vé"
/// ngay trong Map Editor:
/// <list type="bullet">
/// <item><see cref="SeatMapSectionId"/>: gán/bỏ khu vực (null = chuyển về GA thuần).</item>
/// <item><see cref="Capacity"/>: null = giữ nguyên; có giá trị = điều chỉnh trước publish.</item>
/// </list>
/// Validate chéo module qua ISeatMapReader: capacity không vượt sức chứa khu vực;
/// đồng thời kiểm tra TỔNG capacity các hạng vé khác đang gắn cùng khu vực.
/// </summary>
public sealed record UpdateTicketTypeCommand(
    Guid TicketTypeId,
    Guid OrganizerId,
    Guid? SeatMapSectionId,
    bool SeatMapSectionSpecified,
    int? Capacity,
    Guid OrganizationId = default);

public sealed class UpdateTicketTypeCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly ISeatMapReader _seatMapReader;
    private readonly ILogger<UpdateTicketTypeCommandHandler> _logger;

    public UpdateTicketTypeCommandHandler(
        ICatalogRepository repository,
        ISeatMapReader seatMapReader,
        ILogger<UpdateTicketTypeCommandHandler> logger)
    {
        _repository = repository;
        _seatMapReader = seatMapReader;
        _logger = logger;
    }

    public async Task<Domain.Entities.TicketType> HandleAsync(UpdateTicketTypeCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventByTicketTypeIdAsync(command.TicketTypeId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event for ticket type {command.TicketTypeId} not found.");

        if (eventAggregate.OrganizerId != command.OrganizerId || (command.OrganizationId != default && eventAggregate.OrganizationId != command.OrganizationId))
        {
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
        }

        if (eventAggregate.Status is not (Domain.Enums.EventStatus.Draft or Domain.Enums.EventStatus.PendingReview))
        {
            throw new ConflictException(
                BusinessErrorCodes.ShowNotEditable,
                "Chỉ chỉnh được liên kết khu vực/capacity khi sự kiện còn nháp hoặc chờ duyệt.");
        }

        var ticketType = eventAggregate.Shows
            .SelectMany(s => s.TicketTypes)
            .FirstOrDefault(t => t.Id == command.TicketTypeId)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Ticket type {command.TicketTypeId} not found.");

        var targetSectionId = command.SeatMapSectionSpecified ? command.SeatMapSectionId : ticketType.SeatMapSectionId;
        var targetCapacity = command.Capacity ?? ticketType.Capacity;

        // ===== Validate theo khu vực đích =====
        if (targetSectionId is { } sectionId)
        {
            var sectionVenueId = await _seatMapReader.GetSectionVenueIdAsync(sectionId, ct);
            if (eventAggregate.VenueId is not null && sectionVenueId != eventAggregate.VenueId)
                throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                    $"Khu vực {sectionId} không thuộc venue của event.");
            if (eventAggregate.VenueId is null && sectionVenueId is not null)
                throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound,
                    "Event online không thể dùng section thuộc venue.");

            var currentShow = eventAggregate.Shows.First(s => s.TicketTypes.Any(t => t.Id == ticketType.Id));
            if (currentShow.TicketTypes.Any(t => t.Id != ticketType.Id && t.SeatMapSectionId == sectionId))
                throw new ConflictException(BusinessErrorCodes.ShowNotEditable,
                    "A show can only have one ticket type per seat-map section.");

            var sectionCapacity = await _seatMapReader.GetSectionCapacityAsync(sectionId, ct);
            if (sectionCapacity is null)
            {
                throw new ValidationException(
                    BusinessErrorCodes.SeatMapSectionNotFound,
                    $"Khu vực {sectionId} không tồn tại hoặc chưa có sức chứa.");
            }

            // Tổng capacity mọi hạng vé KHÁC đang gắn cùng khu vực
            var othersCapacity = currentShow.TicketTypes
                .Where(t => t.Id != ticketType.Id && t.SeatMapSectionId == sectionId)
                .Sum(t => t.Capacity);

            if (othersCapacity + targetCapacity > sectionCapacity.Value)
            {
                throw new ValidationException(
                    BusinessErrorCodes.SeatMapSectionCapacityExceeded,
                    $"Tổng capacity các hạng vé gắn khu vực này ({othersCapacity + targetCapacity}) vượt sức chứa ({sectionCapacity.Value}).");
            }
        }

        if (command.SeatMapSectionSpecified)
        {
            ticketType.RelinkSeatMap(command.SeatMapSectionId);
        }

        if (command.Capacity.HasValue && command.Capacity.Value != ticketType.Capacity)
        {
            ticketType.SetCapacityBeforePublish(command.Capacity.Value);
        }

        await _repository.SaveChangesAsync(ct);
        _logger.LogInformation(
            "Catalog ticket type {TicketTypeId} updated: seatMapSection={SectionId}, capacity={Capacity}.",
            ticketType.Id, ticketType.SeatMapSectionId?.ToString() ?? "GA", ticketType.Capacity);
        return ticketType;
    }
}
