using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Options;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.Infrastructure.Outbox;
using Npgsql;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Submit Event cho review. Auto-approve nếu Catalog:AutoApproveEvents=true (mặc định).
/// Khi publish, ghi EventPublishedIntegrationEvent (gộp toàn bộ TicketType) vào Outbox —
/// Inventory khởi tạo tồn kho, Notification thông báo.
/// </summary>
public sealed class SubmitEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly CatalogOptions _options;
    private readonly IMapVersionReader _mapVersions;
    private readonly ILogger<SubmitEventCommandHandler> _logger;

    public SubmitEventCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        CatalogOptions options,
        IMapVersionReader mapVersions,
        ILogger<SubmitEventCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _options = options;
        _mapVersions = mapVersions;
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
            show.TicketTypes.Any(ticket => ticket.SeatMapSectionId is not null));
        if (eventAggregate.Mode != Domain.Enums.EventMode.Offline && !hasReservedTickets) return;

        foreach (var show in activeShows)
        {
            var needsSnapshot = eventAggregate.Mode == Domain.Enums.EventMode.Offline
                || show.TicketTypes.Any(ticket => ticket.SeatMapSectionId is not null);
            if (!needsSnapshot) continue;
            if (show.MapVersionId is not { } versionId)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Mọi suất có reserved seating cần map version trước khi publish.");
            var map = await _mapVersions.GetMapAsync(versionId, ct);
            if (map is null || map.VenueId != eventAggregate.VenueId)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Map version không hợp lệ hoặc không thuộc venue của event.");
            var liveRevision = eventAggregate.VenueId is { } venueId
                ? await _mapVersions.GetLiveRevisionAsync(venueId, ct)
                : 0;
            if (map.Version != liveRevision)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Bản đồ live đã thay đổi; hãy tạo lại snapshot trước khi publish.");
            foreach (var ticket in show.TicketTypes.Where(t => t.SeatMapSectionId is not null))
            {
                var sectionId = ticket.SeatMapSectionId!.Value;
                var capacity = map.GetSectionCapacity(sectionId);
                if (capacity is null || !map.IsTicketCapacityValid(sectionId, ticket.Capacity))
                    throw new ConflictException(BusinessErrorCodes.EventNotPublishable,
                        $"Hạng vé {ticket.Id} không còn hợp lệ với section trong map version.");
            }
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
                        t.SaleEndAt)))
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
