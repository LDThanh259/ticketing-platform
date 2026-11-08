using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Options;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Infrastructure.Outbox;
using Npgsql;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Submit Event cho admin review. Chỉ cấu hình AutoApproveEvents mới bật auto-approve.
/// Khi publish, ghi EventPublishedIntegrationEvent (gộp toàn bộ TicketType) vào Outbox —
/// Inventory khởi tạo tồn kho, Notification thông báo.
/// </summary>
public sealed class SubmitEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly CatalogOptions _options;
    private readonly IMapVersionReader _mapVersions;
    private readonly IEventPaymentCurrencySupport _paymentCurrencySupport;
    private readonly ILogger<SubmitEventCommandHandler> _logger;

    public SubmitEventCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        CatalogOptions options,
        IMapVersionReader mapVersions,
        IEventPaymentCurrencySupport paymentCurrencySupport,
        ILogger<SubmitEventCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _options = options;
        _mapVersions = mapVersions;
        _paymentCurrencySupport = paymentCurrencySupport;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(SubmitEventCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, command.OrganizerId, command.OrganizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        if (eventAggregate.Status == Domain.Enums.EventStatus.Published)
            throw new ConflictException(BusinessErrorCodes.EventAlreadyPublished, "Event is already published.");

        // Keep the early validation for useful feedback; the locked transaction
        // below repeats it against the aggregate that will actually publish.
        await ValidateMapSnapshotsAsync(eventAggregate, ct);

        await _repository.CommitEventAsync(
            command.EventId,
            eventAggregate.VenueId,
            async current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");
                if (current.OrganizerId != command.OrganizerId || current.OrganizationId != command.OrganizationId)
                    throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Event is outside the actor scope.");
                if (current.Status == Domain.Enums.EventStatus.Published)
                    throw new ConflictException(BusinessErrorCodes.EventAlreadyPublished, "Event is already published.");

                await ValidateMapSnapshotsAsync(current, ct);
                if (_options.AutoApproveEvents)
                    EventCurrencyPolicy.EnsureSupportedForPublishing(current.Currency, _paymentCurrencySupport);
                try
                {
                    current.SubmitForReview(autoApprove: _options.AutoApproveEvents);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.EventNotPublishable, ex.Message);
                }
            },
            (current, connection, transaction) =>
                current?.Status == Domain.Enums.EventStatus.Published
                    ? PublishIntegrationEventAsync(current, connection, transaction, ct)
                    : Task.CompletedTask,
            ct);

        var submitted = await _repository.GetEventByIdAsync(command.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");
        _logger.LogInformation(
            "Catalog event {EventId} submitted; status now {Status} (autoApprove={AutoApprove}).",
            submitted.Id, submitted.Status, _options.AutoApproveEvents);
        return submitted;
    }

    private async Task ValidateMapSnapshotsAsync(Event eventAggregate, CancellationToken ct)
    {
        var activeShows = eventAggregate.Shows
            .Where(show => show.Status is not (Domain.Enums.ShowStatus.Cancelled or Domain.Enums.ShowStatus.Completed))
            .ToList();
        var hasReservedTickets = activeShows.Any(show =>
            show.TicketTypes.Any(ticket => ticket.SeatMapSectionId is not null
                && ticket.Status is not Domain.Enums.TicketTypeStatus.Closed));
        if (eventAggregate.Mode != Domain.Enums.EventMode.Offline && !hasReservedTickets) return;

        foreach (var show in activeShows)
        {
            var unconfiguredTicket = show.TicketTypes.FirstOrDefault(t =>
                t.Status is not Domain.Enums.TicketTypeStatus.Closed && t.SalesMode == Domain.Enums.TicketSalesMode.Unconfigured);
            if (unconfiguredTicket is not null)
            {
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable,
                    $"Hạng vé \"{unconfiguredTicket.Name}\" chưa được cấu hình chế độ bán trước khi gửi duyệt.");
            }

            var needsSnapshot = eventAggregate.Mode == Domain.Enums.EventMode.Offline
                || show.TicketTypes.Any(ticket => ticket.SeatMapSectionId is not null
                    && ticket.Status is not Domain.Enums.TicketTypeStatus.Closed);
            if (!needsSnapshot) continue;
            if (show.MapVersionId is not { } versionId)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Mọi suất có reserved seating cần map version trước khi publish.");
            var map = await _mapVersions.GetMapAsync(versionId, ct);
            if (map is null || map.VenueId != eventAggregate.VenueId)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Map version không hợp lệ hoặc không thuộc venue của event.");
            foreach (var ticket in show.TicketTypes.Where(t =>
                         t.SeatMapSectionId is not null
                         && t.Status is not Domain.Enums.TicketTypeStatus.Closed))
            {
                var sectionId = ticket.SeatMapSectionId!.Value;
                var capacity = map.GetSectionCapacity(sectionId);
                var seatIds = ticket.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToArray();
                if (capacity is null || !map.IsTicketCapacityValid(sectionId, ticket.Capacity, seatIds.Length == 0 ? null : seatIds))
                    throw new ConflictException(BusinessErrorCodes.EventNotPublishable,
                        $"Hạng vé {ticket.Id} không còn hợp lệ với section trong map version.");
            }

            var showAllocations = show.TicketTypes
                .Where(ticket => ticket.Status is not Domain.Enums.TicketTypeStatus.Closed)
                .Select(ticket =>
                {
                    var seatIds = ticket.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToArray();
                    return new ShowTicketAllocation(
                        ticket.SeatMapSectionId,
                        ticket.Capacity,
                        seatIds.Length == 0 ? null : seatIds);
                });
            if (!map.AreShowTicketAllocationsValid(showAllocations))
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable,
                    "Các hạng vé phải dùng ghế riêng biệt và tổng sức chứa mỗi khu vực không được vượt quá map.");
        }
    }

    private async Task PublishIntegrationEventAsync(Event eventAggregate, NpgsqlConnection? connection, NpgsqlTransaction? transaction, CancellationToken ct)
    {
        var payload = new EventPublishedIntegrationEvent(
            eventAggregate.Id,
            eventAggregate.OrganizerId,
            eventAggregate.Title,
            eventAggregate.StartAt,
            eventAggregate.EndAt,
            eventAggregate.Status.ToString(),
            eventAggregate.Shows
                .Where(s => s.Status is not (Domain.Enums.ShowStatus.Cancelled or Domain.Enums.ShowStatus.Completed))
                // Vé đã đóng là đã rút khỏi bán: không được công bố hay provision.
                .SelectMany(s => s.TicketTypes
                    .Where(t => t.Status is not Domain.Enums.TicketTypeStatus.Closed)
                    .Select(t => new TicketTypePayload(
                        t.Id,
                        t.ShowId,
                        t.Name,
                        t.Price,
                        t.Capacity,
                        t.MinPerOrder,
                        t.MaxPerOrder,
                        t.SeatMapSectionId,
                        s.MapVersionId,
                        t.SaleStartAt,
                        t.SaleEndAt,
                        t.SeatAllocations.Count == 0
                            ? null
                            : t.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToList())))
                .ToList(),
            DateTimeOffset.UtcNow);

        if (connection is null)
        {
            await _outbox.WriteAsync(
                "event", eventAggregate.Id.ToString(), CatalogEventTypes.EventPublished, payload, ct);
            return;
        }

        await _outbox.WriteAsync(
            "event",
            eventAggregate.Id.ToString(),
            CatalogEventTypes.EventPublished,
            payload, connection, transaction,
            ct);
    }
}
