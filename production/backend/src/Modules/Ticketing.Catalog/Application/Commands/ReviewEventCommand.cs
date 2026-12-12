using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Contracts;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Outbox;
using Npgsql;

namespace Ticketing.Catalog.Application.Commands;

public sealed record ReviewEventCommand(Guid EventId, bool Approve, string? Reason, DateTime? ExpectedUpdatedAt, Guid ReviewerId, bool? IsFeatured = null);

public sealed class ReviewEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly IAuditLogService _audit;
    private readonly IMapVersionReader _mapVersions;
    private readonly IEventPaymentCurrencySupport _paymentCurrencySupport;

    public ReviewEventCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        IAuditLogService audit,
        IMapVersionReader mapVersions,
        IEventPaymentCurrencySupport paymentCurrencySupport)
    {
        _repository = repository;
        _outbox = outbox;
        _audit = audit;
        _mapVersions = mapVersions;
        _paymentCurrencySupport = paymentCurrencySupport;
    }

    public async Task<Event> HandleAsync(ReviewEventCommand command, CancellationToken ct = default)
    {
        var aggregate = await _repository.GetEventByIdAsync(command.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");
        if (aggregate.Status != EventStatus.PendingReview)
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Only events in PendingReview can be approved or rejected.");
        if (command.ExpectedUpdatedAt is { } expected && TruncateToMicroseconds(aggregate.UpdatedAt) != TruncateToMicroseconds(expected.ToUniversalTime()))
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Event changed; reload before reviewing.");
        if (command.Approve)
        {
            try { await ValidateMapSnapshotsAsync(aggregate, ct); }
            catch (ArgumentException ex) { throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message); }
            catch (InvalidOperationException ex) { throw new ConflictException(BusinessErrorCodes.EventNotPublishable, ex.Message); }
        }

        await _repository.CommitEventAsync(
            command.EventId,
            aggregate.VenueId,
            async current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");
                if (current.Status != EventStatus.PendingReview)
                    throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Only events in PendingReview can be approved or rejected.");
                if (command.ExpectedUpdatedAt is { } expected && TruncateToMicroseconds(current.UpdatedAt) != TruncateToMicroseconds(expected.ToUniversalTime()))
                    throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Event changed; reload before reviewing.");

                try
                {
                    if (command.Approve)
                    {
                        await ValidateMapSnapshotsAsync(current, ct);
                        EventCurrencyPolicy.EnsureSupportedForPublishing(current.Currency, _paymentCurrencySupport);
                        current.Approve();
                        // Admin quyết định tại lúc duyệt: đưa sự kiện lên slide trang chủ
                        // hay không. Null = giữ nguyên cờ hiện tại (organizer/dữ liệu cũ).
                        if (command.IsFeatured is { } featured) current.SetFeatured(featured);
                    }
                    else current.RejectReview(command.Reason ?? string.Empty);
                }
                catch (ArgumentException ex) { throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message); }
                catch (InvalidOperationException ex) { throw new ConflictException(BusinessErrorCodes.EventNotPublishable, ex.Message); }
            },
            async (current, connection, transaction) =>
            {
                if (current is null) return;
                object outboxPayload = command.Approve
                    ? new EventPublishedIntegrationEvent(
                        current.Id, current.OrganizerId, current.Title, current.StartAt, current.EndAt,
                        current.Status.ToString(), current.Shows
                            .Where(s => s.Status is not (ShowStatus.Cancelled or ShowStatus.Completed))
                            // Vé đã đóng là đã rút khỏi bán: không được công bố hay provision.
                            .SelectMany(s => s.TicketTypes
                                .Where(t => t.Status is not TicketTypeStatus.Closed)
                                .Select(t => new TicketTypePayload(
                                    t.Id, t.ShowId, t.Name, t.Price, t.Capacity, t.MinPerOrder, t.MaxPerOrder,
                                    t.SeatMapSectionId, null, t.SaleStartAt, t.SaleEndAt,
                                    t.SeatAllocations.Count == 0
                                        ? null
                                        : t.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToList()))).ToList(), DateTimeOffset.UtcNow)
                    : new EventRejectedIntegrationEvent(
                        current.Id, current.OrganizerId, command.ReviewerId, command.Reason?.Trim() ?? string.Empty, DateTimeOffset.UtcNow);
                var audit = new AuditLogEntry(
                    Guid.NewGuid(),
                    command.ReviewerId,
                    command.Approve ? "catalog.event.approve" : "catalog.event.reject",
                    "event",
                    current.Id.ToString("N"),
                    AuditLog.Metadata(
                        ("organizerId", current.OrganizerId), ("reason", command.Reason),
                        ("isFeatured", command.Approve && command.IsFeatured is { } f ? f.ToString() : null)),
                    null,
                    null,
                    DateTime.UtcNow);

                await WriteAuditAsync(audit, connection, transaction, ct);
                var eventType = command.Approve
                    ? CatalogEventTypes.EventPublished
                    : CatalogEventTypes.EventRejected;
                if (connection is null)
                    await _outbox.WriteAsync("event", current.Id.ToString(), eventType, outboxPayload, ct);
                else
                    await _outbox.WriteAsync(
                        "event", current.Id.ToString(), eventType, outboxPayload,
                        connection, transaction, ct);
            },
            ct);

        return await _repository.GetEventByIdAsync(command.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");
    }

    private async Task ValidateMapSnapshotsAsync(Event aggregate, CancellationToken ct)
    {
        var activeShows = aggregate.Shows
            .Where(show => show.Status is not (ShowStatus.Cancelled or ShowStatus.Completed))
            .ToList();
        var hasReservedTickets = activeShows.Any(show =>
            show.TicketTypes.Any(ticket => ticket.SeatMapSectionId is not null
                && ticket.Status is not TicketTypeStatus.Closed));
        if (aggregate.Mode != EventMode.Offline && !hasReservedTickets) return;
        foreach (var show in activeShows)
        {
            var unconfiguredTicket = show.TicketTypes.FirstOrDefault(t =>
                t.Status is not TicketTypeStatus.Closed && t.SalesMode == TicketSalesMode.Unconfigured);
            if (unconfiguredTicket is not null)
            {
                throw new InvalidOperationException($"Hạng vé \"{unconfiguredTicket.Name}\" chưa được cấu hình chế độ bán trước khi duyệt.");
            }

            var needsSnapshot = aggregate.Mode == EventMode.Offline
                || show.TicketTypes.Any(ticket => ticket.SeatMapSectionId is not null
                    && ticket.Status is not TicketTypeStatus.Closed);
            if (!needsSnapshot) continue;
            var map = await _repository.GetShowMapAsync(show.Id, ct);
            if (map is null || map.VenueId != aggregate.VenueId)
                throw new InvalidOperationException("Map version không hợp lệ hoặc không thuộc venue của event.");
            foreach (var ticket in show.TicketTypes.Where(t =>
                         t.SeatMapSectionId is not null
                         && t.Status is not TicketTypeStatus.Closed))
            {
                var sectionId = ticket.SeatMapSectionId!.Value;
                var capacity = map.GetSectionCapacity(sectionId);
                var seatIds = ticket.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToArray();
                if (capacity is null
                    || (map.GetSectionLayout(sectionId)?.Type == MapSectionType.Seated && seatIds.Length != ticket.Capacity)
                    || !map.IsTicketCapacityValid(sectionId, ticket.Capacity, seatIds))
                    throw new InvalidOperationException($"Hạng vé {ticket.Id} không còn hợp lệ với map version.");
            }

            var showAllocations = show.TicketTypes
                .Where(ticket => ticket.Status is not TicketTypeStatus.Closed)
                .Select(ticket =>
                {
                    var seatIds = ticket.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToArray();
                    return new ShowTicketAllocation(
                        ticket.SeatMapSectionId,
                        ticket.Capacity,
                        seatIds.Length == 0 ? null : seatIds);
                });
            if (!map.AreShowTicketAllocationsValid(showAllocations))
                throw new InvalidOperationException(
                    "Các hạng vé phải dùng ghế riêng biệt và tổng sức chứa mỗi khu vực không được vượt quá map.");
        }
    }

    private Task WriteAuditAsync(AuditLogEntry entry, NpgsqlConnection? connection, NpgsqlTransaction? transaction, CancellationToken ct)
        => connection is null || transaction is null
            ? _audit.WriteAsync(entry, ct)
            : _audit.WriteInTransactionAsync(entry, connection, transaction, ct);

    private static DateTime TruncateToMicroseconds(DateTime value)
    {
        var utc = value.ToUniversalTime();
        return new DateTime(utc.Ticks - utc.Ticks % 10, DateTimeKind.Utc);
    }
}
