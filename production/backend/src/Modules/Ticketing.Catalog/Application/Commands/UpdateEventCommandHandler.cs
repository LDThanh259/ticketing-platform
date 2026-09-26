using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Sửa thông tin Event — chỉ khi Event còn Draft và thuộc organizer hiện tại.
/// </summary>
public sealed class UpdateEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IMediaReader _mediaReader;
    private readonly ILogger<UpdateEventCommandHandler> _logger;

    public UpdateEventCommandHandler(
        ICatalogRepository repository,
        IMediaReader mediaReader,
        ILogger<UpdateEventCommandHandler> logger)
    {
        _repository = repository;
        _mediaReader = mediaReader;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(UpdateEventCommand command, Guid organizerId, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var rawCategorySlugs = command.CategorySlugs;
        var categorySlugs = rawCategorySlugs
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .Select(slug => slug.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (categorySlugs.Length != rawCategorySlugs.Count(slug => !string.IsNullOrWhiteSpace(slug)))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Duplicate category slugs are not allowed.");
        if (categorySlugs.Any(slug => !CategoryCatalog.IsValidSlug(slug)))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "One or more category slugs are unknown.");
        }
        var categories = await _repository.GetCategoriesBySlugsAsync(categorySlugs, ct);
        if (categories.Count != categorySlugs.Length)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "One or more category slugs are inactive or unknown.");

        var eventAggregate = await _repository.GetEventForOrganizerAsync(command.EventId, organizerId, command.OrganizationId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        if (command.BannerMediaId is null)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                "Banner media is required.");
        }

        var bannerExists = await _mediaReader.ExistsImageAsync(
            command.BannerMediaId.Value,
            "Catalog",
            organizerId,
            command.OrganizationId,
            ownerEntityId: eventAggregate.Id,
            cancellationToken: ct);
        if (!bannerExists)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                $"Banner media {command.BannerMediaId} does not exist or is not ready.");
        }

        foreach (var mediaId in new[] { command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            if (!await _mediaReader.ExistsImageAsync(
                    mediaId,
                    "Catalog",
                    organizerId,
                    command.OrganizationId,
                    ownerEntityId: eventAggregate.Id,
                    cancellationToken: ct))
            {
                throw new ValidationException(
                    BusinessErrorCodes.MediaBannerNotFound,
                    $"Media {mediaId} does not exist, is not ready, or is not an image.");
            }
        }

        if (command.Mode == Domain.Enums.EventMode.Offline && command.VenueId is not null)
        {
            var venue = await _repository.GetVenueByIdAsync(command.VenueId.Value, ct);
            if (venue is null || venue.OrganizerId != organizerId || venue.OrganizationId != command.OrganizationId)
            {
                throw new ValidationException(
                    BusinessErrorCodes.VenueNotFound,
                    $"Venue {command.VenueId} does not exist.");
            }
        }

        Event? updatedAggregate = null;
        await _repository.CommitEventAsync(
            command.EventId,
            eventAggregate.VenueId,
            async current =>
            {
                if (current is null)
                    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");
                if (current.OrganizerId != organizerId || current.OrganizationId != command.OrganizationId)
                    throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
                if (current.Status != Domain.Enums.EventStatus.Draft)
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Only draft events can be edited.");
                try
                {
                    current.UpdateDetails(
                        command.Title, command.Description, categorySlugs.FirstOrDefault(), command.Mode,
                        command.VenueId, command.BannerMediaId, command.BannerMobileMediaId,
                        command.DeliveryMode, command.RefundPolicy, command.SupportContactName,
                        command.SupportContactPhone, command.SeoKeywords, command.BankName,
                        command.BankAccountNumber, command.BankAccountHolder, command.BankBranch,
                        command.OrganizerName, command.OrganizerInfo, command.OrganizerLogoMediaId,
                        command.StartAt, command.EndAt,
                        isFeatured: command.IsFeatured ?? current.IsFeatured);
                    current.SetCategories(await _repository.GetCategoriesBySlugsAsync(categorySlugs, ct));
                }
                catch (ArgumentException ex)
                {
                    throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, ex.Message);
                }
                updatedAggregate = current;
            },
            (_, _, _) => Task.CompletedTask,
            ct,
            targetVenueId: command.VenueId);
        eventAggregate = updatedAggregate ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");
        foreach (var mediaId in new[] { command.BannerMediaId, command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            await _mediaReader.AttachOwnerAsync(
                mediaId,
                "Catalog",
                eventAggregate.Id,
                organizerId,
                command.OrganizationId,
                ct);
        }

        _logger.LogInformation("Catalog event {EventId} updated by organizer {OrganizerId}.",
            eventAggregate.Id, organizerId);
        return eventAggregate;
    }
}
