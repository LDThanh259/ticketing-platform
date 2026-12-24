using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Hủy Event — hợp lệ từ Draft | PendingReview | Published.
/// Ghi EventCancelledIntegrationEvent vào Outbox; Payment tạo refund exception cho các order Paid.
/// </summary>
public sealed class CancelEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly ILogger<CancelEventCommandHandler> _logger;

    public CancelEventCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        ILogger<CancelEventCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(CancelEventCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var reason = command.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 1000)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Cancellation reason is required and must be at most 1000 characters.");
        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, command.OrganizerId, command.OrganizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        Event? cancelled = null;
        await _repository.CommitEventAsync(
            eventAggregate.Id,
            eventAggregate.VenueId,
            current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventAggregate.Id} not found.");
                if (current.OrganizerId != command.OrganizerId || current.OrganizationId != command.OrganizationId)
                    throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");
                // Kiểm tra trong khóa: sự kiện đổi sau khi người dùng xem trước (ví dụ vừa được duyệt)
                // thì số đơn/tiền hoàn họ đã xác nhận không còn đúng.
                if (command.ExpectedUpdatedAt is { } expected
                    && TruncateToMicroseconds(current.UpdatedAt) != TruncateToMicroseconds(expected))
                    throw new ConflictException(BusinessErrorCodes.InvalidEventStatusTransition, "Event changed since the cancellation preview; reload before cancelling.");
                try
                {
                    current.Cancel(reason);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.InvalidEventStatusTransition, ex.Message);
                }
                cancelled = current;
                return Task.CompletedTask;
            },
            (_, connection, transaction) => connection is null
                ? _outbox.WriteAsync(
                    "event",
                    eventAggregate.Id.ToString(),
                    CatalogEventTypes.EventCancelled,
                    new EventCancelledIntegrationEvent(eventAggregate.Id, reason, DateTimeOffset.UtcNow, command.NotifyBuyers),
                    ct)
                : _outbox.WriteAsync(
                    "event",
                    eventAggregate.Id.ToString(),
                    CatalogEventTypes.EventCancelled,
                    new EventCancelledIntegrationEvent(eventAggregate.Id, reason, DateTimeOffset.UtcNow, command.NotifyBuyers),
                    connection, transaction, ct),
            ct);

        var result = cancelled ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventAggregate.Id} not found.");

        _logger.LogInformation("Catalog event {EventId} cancelled by organizer {OrganizerId}.",
            eventAggregate.Id, command.OrganizerId);
        return result;
    }

    private static DateTime TruncateToMicroseconds(DateTime value)
    {
        var utc = value.ToUniversalTime();
        return new DateTime(utc.Ticks - utc.Ticks % 10, DateTimeKind.Utc);
    }
}
