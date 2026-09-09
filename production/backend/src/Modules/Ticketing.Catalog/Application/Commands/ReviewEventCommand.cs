using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.Commands;

public sealed record ReviewEventCommand(Guid EventId, bool Approve, string? Reason, DateTime? ExpectedUpdatedAt);

public sealed class ReviewEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IOutboxRepository _outbox;

    public ReviewEventCommandHandler(ICatalogRepository repository, IOutboxRepository outbox)
    {
        _repository = repository;
        _outbox = outbox;
    }

    public async Task<Event> HandleAsync(ReviewEventCommand command, CancellationToken ct = default)
    {
        var aggregate = await _repository.GetEventByIdAsync(command.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");
        if (command.ExpectedUpdatedAt is { } expected && aggregate.UpdatedAt != expected.ToUniversalTime())
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Event changed; reload before reviewing.");
        try
        {
            if (command.Approve) aggregate.Approve();
            else aggregate.RejectReview(command.Reason ?? string.Empty);
        }
        catch (ArgumentException ex) { throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message); }
        catch (InvalidOperationException ex) { throw new ConflictException(BusinessErrorCodes.EventNotPublishable, ex.Message); }

        if (!command.Approve)
        {
            await _repository.SaveChangesAsync(ct);
            return aggregate;
        }

        var payload = new EventPublishedIntegrationEvent(
            aggregate.Id, aggregate.OrganizerId, aggregate.Title, aggregate.StartAt, aggregate.EndAt,
            aggregate.Status.ToString(), aggregate.Shows.SelectMany(s => s.TicketTypes).Select(t => new TicketTypePayload(
                t.Id, t.ShowId, t.Name, t.Price, t.Capacity, t.MinPerOrder, t.MaxPerOrder,
                t.SeatMapSectionId, t.SaleStartAt, t.SaleEndAt)).ToList(), DateTimeOffset.UtcNow);

        await _repository.CommitWithOutboxAsync(async (connection, transaction) =>
        {
            if (connection is null)
                await _outbox.WriteAsync("event", aggregate.Id.ToString(), CatalogEventTypes.EventPublished, payload, ct);
            else
                await _outbox.WriteAsync("event", aggregate.Id.ToString(), CatalogEventTypes.EventPublished, payload, connection, transaction, ct);
        }, ct);
        return aggregate;
    }
}
