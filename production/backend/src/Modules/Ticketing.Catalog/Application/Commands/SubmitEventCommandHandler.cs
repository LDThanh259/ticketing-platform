using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Options;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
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
    private readonly ILogger<SubmitEventCommandHandler> _logger;

    public SubmitEventCommandHandler(
        ICatalogRepository repository,
        IOutboxRepository outbox,
        CatalogOptions options,
        ILogger<SubmitEventCommandHandler> logger)
    {
        _repository = repository;
        _outbox = outbox;
        _options = options;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(SubmitEventCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, command.OrganizerId, command.OrganizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        if (eventAggregate.Status == Domain.Enums.EventStatus.Published)
        {
            throw new ConflictException(BusinessErrorCodes.EventAlreadyPublished, "Event is already published.");
        }

        try
        {
            eventAggregate.SubmitForReview(autoApprove: _options.AutoApproveEvents);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, ex.Message);
        }

        if (eventAggregate.Status == Domain.Enums.EventStatus.Published)
        {
            await _repository.CommitWithOutboxAsync(
                (connection, transaction) => PublishIntegrationEventAsync(eventAggregate, connection, transaction, ct), ct);
        }
        else
        {
            await _repository.SaveChangesAsync(ct);
        }

        _logger.LogInformation(
            "Catalog event {EventId} submitted; status now {Status} (autoApprove={AutoApprove}).",
            eventAggregate.Id, eventAggregate.Status, _options.AutoApproveEvents);
        return eventAggregate;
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
                .SelectMany(s => s.TicketTypes)
                .Select(t => new TicketTypePayload(
                    t.Id,
                    t.ShowId,
                    t.Name,
                    t.Price,
                    t.Capacity,
                    t.MinPerOrder,
                    t.MaxPerOrder,
                    t.SeatMapSectionId,
                    t.SaleStartAt,
                    t.SaleEndAt))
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
