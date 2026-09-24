using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Outbox;
using Npgsql;

namespace Ticketing.Catalog.Application.Commands;

public sealed record ReviewEventCommand(Guid EventId, bool Approve, string? Reason, DateTime? ExpectedUpdatedAt, Guid ReviewerId);

public sealed class ReviewEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;
    private readonly IAuditLogService _audit;

    public ReviewEventCommandHandler(ICatalogRepository repository, IOutboxRepository outbox, IAuditLogService audit)
    {
        _repository = repository;
        _outbox = outbox;
        _audit = audit;
    }

    public async Task<Event> HandleAsync(ReviewEventCommand command, CancellationToken ct = default)
    {
        var aggregate = await _repository.GetEventByIdAsync(command.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");
        if (aggregate.Status != EventStatus.PendingReview)
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Only events in PendingReview can be approved or rejected.");
        if (command.ExpectedUpdatedAt is { } expected && TruncateToMicroseconds(aggregate.UpdatedAt) != TruncateToMicroseconds(expected.ToUniversalTime()))
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Event changed; reload before reviewing.");
        try
        {
            if (command.Approve) aggregate.Approve();
            else aggregate.RejectReview(command.Reason ?? string.Empty);
        }
        catch (ArgumentException ex) { throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message); }
        catch (InvalidOperationException ex) { throw new ConflictException(BusinessErrorCodes.EventNotPublishable, ex.Message); }

        var publishedPayload = new EventPublishedIntegrationEvent(
            aggregate.Id, aggregate.OrganizerId, aggregate.Title, aggregate.StartAt, aggregate.EndAt,
            aggregate.Status.ToString(), aggregate.Shows.SelectMany(s => s.TicketTypes).Select(t => new TicketTypePayload(
                t.Id, t.ShowId, t.Name, t.Price, t.Capacity, t.MinPerOrder, t.MaxPerOrder,
                t.SeatMapSectionId, t.SaleStartAt, t.SaleEndAt)).ToList(), DateTimeOffset.UtcNow);
        var rejectedPayload = new EventRejectedIntegrationEvent(
            aggregate.Id, aggregate.OrganizerId, command.ReviewerId, command.Reason?.Trim() ?? string.Empty, DateTimeOffset.UtcNow);
        var audit = new AuditLogEntry(
            Guid.NewGuid(),
            command.ReviewerId,
            command.Approve ? "catalog.event.approve" : "catalog.event.reject",
            "event",
            aggregate.Id.ToString("N"),
            AuditLog.Metadata(("organizerId", aggregate.OrganizerId), ("reason", command.Reason)),
            null,
            null,
            DateTime.UtcNow);

        await _repository.CommitWithOutboxAsync(async (connection, transaction) =>
        {
            await WriteAuditAsync(audit, connection, transaction, ct);
            if (connection is null)
                await _outbox.WriteAsync(
                    "event",
                    aggregate.Id.ToString(),
                    command.Approve ? CatalogEventTypes.EventPublished : CatalogEventTypes.EventRejected,
                    command.Approve ? publishedPayload : rejectedPayload,
                    ct);
            else
                await _outbox.WriteAsync(
                    "event",
                    aggregate.Id.ToString(),
                    command.Approve ? CatalogEventTypes.EventPublished : CatalogEventTypes.EventRejected,
                    command.Approve ? publishedPayload : rejectedPayload,
                    connection,
                    transaction,
                    ct);
        }, ct);
        return aggregate;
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
