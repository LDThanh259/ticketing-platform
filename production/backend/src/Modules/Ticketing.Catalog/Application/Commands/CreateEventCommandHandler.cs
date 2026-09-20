using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Tạo Event (Draft). Banner media bắt buộc — validate qua IMediaReader
/// (application service của Media module, không query thẳng MediaDbContext).
/// </summary>
public sealed class CreateEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IMediaReader _mediaReader;
    private readonly ILogger<CreateEventCommandHandler> _logger;

    public CreateEventCommandHandler(
        ICatalogRepository repository,
        IMediaReader mediaReader,
        ILogger<CreateEventCommandHandler> logger)
    {
        _repository = repository;
        _mediaReader = mediaReader;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(CreateEventCommand command, CancellationToken ct = default)
    {
        // Banner bắt buộc ngay khi tạo (quyết định 2).
        if (command.BannerMediaId is null)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                "Banner media is required when creating an event.");
        }

        var bannerExists = await _mediaReader.ExistsImageAsync(command.BannerMediaId.Value, "Catalog", ct);
        if (!bannerExists)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                $"Banner media {command.BannerMediaId} does not exist or is not ready.");
        }

        foreach (var mediaId in new[] { command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            if (!await _mediaReader.ExistsImageAsync(mediaId, "Catalog", ct))
            {
                throw new ValidationException(
                    BusinessErrorCodes.MediaBannerNotFound,
                    $"Media {mediaId} does not exist, is not ready, or is not an image.");
            }
        }

        var venue = command.VenueId is { } venueId
            ? await _repository.GetVenueByIdAsync(venueId, ct)
            : null;
        if (command.Mode == Domain.Enums.EventMode.Offline && venue is null)
        {
            throw new ValidationException(
                BusinessErrorCodes.VenueNotFound,
                $"Venue {command.VenueId} does not exist.");
        }
        if (venue is not null && venue.OrganizerId != command.OrganizerId)
        {
            throw new NotFoundException(BusinessErrorCodes.VenueNotFound, $"Venue {command.VenueId} does not exist.");
        }

        Event eventAggregate;
        try
        {
            eventAggregate = Event.Create(
                command.Title,
                command.Description,
                command.Category,
                command.Mode,
                command.VenueId,
                command.BannerMediaId,
                command.BannerMobileMediaId,
                command.DeliveryMode,
                command.RefundPolicy,
                command.SupportContactName,
                command.SupportContactPhone,
                command.SeoKeywords,
                command.BankName,
                command.BankAccountNumber,
                command.BankAccountHolder,
                command.BankBranch,
                command.OrganizerName,
                command.OrganizerInfo,
                command.OrganizerLogoMediaId,
                command.OrganizerId,
                command.StartAt,
                command.EndAt);
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
        }

        await _repository.AddEventAsync(eventAggregate, ct);

        // Gán liên kết ngược OwnerEntityId bên Media (orphan cleanup sau này).
        foreach (var mediaId in new[] { command.BannerMediaId, command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            await _mediaReader.AttachOwnerAsync(mediaId, "Catalog", eventAggregate.Id, ct);
        }

        _logger.LogInformation("Catalog event {EventId} created by organizer {OrganizerId}.",
            eventAggregate.Id, command.OrganizerId);
        return eventAggregate;
    }
}
