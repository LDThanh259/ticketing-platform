using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Tạo Show cho Event — chỉ khi Event còn Draft và thuộc organizer hiện tại.
/// </summary>
public sealed class CreateShowCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly ILogger<CreateShowCommandHandler> _logger;

    public CreateShowCommandHandler(
        ICatalogRepository repository,
        ILogger<CreateShowCommandHandler> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task<Show> HandleAsync(CreateShowCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, command.OrganizerId, command.OrganizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        Show? created = null;
        await _repository.CommitEventAsync(
            command.EventId,
            eventAggregate.VenueId,
            current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");
                if (current.OrganizerId != command.OrganizerId || current.OrganizationId != command.OrganizationId)
                    throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
                if (command.ClientId is { } clientId && clientId != Guid.Empty)
                {
                    created = current.Shows.FirstOrDefault(s => s.Id == clientId);
                    if (created is not null) return Task.CompletedTask;
                }
                try
                {
                    created = current.AddShow(command.StartAt, command.EndAt, id: command.ClientId);
                }
                catch (ArgumentException ex)
                {
                    throw new ValidationException(BusinessErrorCodes.ShowTimeOutOfEventRange, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, ex.Message);
                }
                return Task.CompletedTask;
            },
            (_, _, _) => Task.CompletedTask,
            ct);
        var show = created ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show was not created.");
        _logger.LogInformation("Catalog show {ShowId} added to event {EventId}.",
            show.Id, command.EventId);
        return show;
    }
}
