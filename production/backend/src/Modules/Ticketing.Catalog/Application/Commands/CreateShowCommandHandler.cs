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
        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, command.OrganizerId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        Show show;
        try
        {
            show = eventAggregate.AddShow(command.StartAt, command.EndAt);
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(BusinessErrorCodes.ShowTimeOutOfEventRange, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(BusinessErrorCodes.EventNotEditable, ex.Message);
        }

        await _repository.SaveChangesAsync(ct);
        _logger.LogInformation("Catalog show {ShowId} added to event {EventId}.",
            show.Id, command.EventId);
        return show;
    }
}