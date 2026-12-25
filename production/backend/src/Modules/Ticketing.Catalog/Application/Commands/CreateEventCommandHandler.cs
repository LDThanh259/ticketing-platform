using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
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
        ILogger<CreateEventCommandHandler> logger,
        EventScope? scope = null)
    {
        _repository = repository;
        _scope = scope ?? EventScope.Legacy(repository);
        _mediaReader = mediaReader;
        _logger = logger;
    }

    private readonly EventScope _scope;

    public async Task<Event> HandleAsync(CreateEventCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        // null/blank = USD. Mã lạ bị từ chối với mã lỗi riêng để client hiện thông báo
        // đúng nguyên nhân, thay vì lỗi validation chung chung.
        var currency = EventCurrencyPolicy.Resolve(command.Currency);

        if (command.ExternalSource is { } externalSource)
        {
            if (command.ClientId is not { } importId || importId == Guid.Empty)
                throw new ValidationException(BusinessErrorCodes.ValidationError,
                    "ClientId is required for an idempotent external source import.");
            ExternalSourceRegistrationValidator.Validate(externalSource, importId);
        }

        // The wizard uses the client key as the entity id. Replaying a request after
        // a lost response therefore returns the already-created event instead of
        // creating a second event.
        if (command.ClientId is { } clientId && clientId != Guid.Empty)
        {
            var existing = await _repository.GetEventByIdAsync(clientId, ct);
            if (existing is not null)
            {
                if (existing.OrganizerId != command.OrganizerId || existing.OrganizationId != command.OrganizationId)
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Client event id is already in use.");

                if (command.ExternalSource is { } retrySource)
                {
                    var candidate = CreateSource(retrySource, existing.Id, command.OrganizationId, command.OrganizerId);
                    var registered = await _repository.GetImportSourceAsync(
                        candidate.Provider, candidate.SourceId, command.OrganizationId, ct);
                    if (registered is null || !registered.Matches(candidate))
                        throw new ConflictException(BusinessErrorCodes.Conflict,
                            "The client event ID is already in use by a different source payload.");
                }

                // Repair ownership if the first request committed the event but
                // lost its response while attaching media.
                foreach (var mediaId in new[] { existing.BannerMediaId, existing.BannerMobileMediaId, existing.OrganizerLogoMediaId }.OfType<Guid>())
                {
                    if (!await _mediaReader.ExistsImageAsync(
                            mediaId, "Catalog", command.OrganizerId, command.OrganizationId,
                            ownerEntityId: existing.Id, cancellationToken: ct))
                        throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Media is no longer available for this event.");
                    await _mediaReader.AttachOwnerAsync(
                        mediaId, "Catalog", existing.Id, command.OrganizerId, command.OrganizationId, ct);
                }
                return existing;
            }
        }

        if (command.ExternalSource is { } registration &&
            (await _repository.RegisteredTicketboxIdsAsync([registration.SourceId.Trim()], ct)).Count != 0)
            throw new ConflictException(BusinessErrorCodes.Conflict, "Source already registered.");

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

        // Banner bắt buộc ngay khi tạo (quyết định 2).
        if (command.BannerMediaId is null)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                "Banner media is required when creating an event.");
        }

        var bannerExists = await _mediaReader.ExistsImageAsync(
            command.BannerMediaId.Value,
            "Catalog",
            command.OrganizerId,
            command.OrganizationId,
            ownerEntityId: null,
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
                    command.OrganizerId,
                    command.OrganizationId,
                    ownerEntityId: null,
                    cancellationToken: ct))
            {
                throw new ValidationException(
                    BusinessErrorCodes.MediaBannerNotFound,
                    $"Media {mediaId} does not exist, is not ready, or is not an image.");
            }
        }

        var venue = command.VenueId is { } venueId
            ? await _repository.GetVenueByIdAsync(venueId, ct)
            : null;        if (command.Mode == Domain.Enums.EventMode.Offline && venue is null)
        {
            throw new ValidationException(
                BusinessErrorCodes.VenueNotFound,
                $"Venue {command.VenueId} does not exist.");
        }
        // Q10: flag bật thì dùng được mọi địa điểm của tổ chức (chỉ đọc); tắt thì chỉ địa điểm của mình.
        if (venue is not null && (venue.OrganizationId != command.OrganizationId
            || (!_scope.MembershipEnabled && venue.OrganizerId != command.OrganizerId)))
        {
            throw new NotFoundException(BusinessErrorCodes.VenueNotFound, $"Venue {command.VenueId} does not exist.");
        }

        Event eventAggregate;
        try
        {
            eventAggregate = Event.Create(
                command.Title,
                command.Description,
                categorySlugs.FirstOrDefault(),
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
                command.EndAt,
                isFeatured: command.IsFeatured,
                organizationId: command.OrganizationId,
                 id: command.ClientId,
                currency: currency);
            eventAggregate.SetCategories(categories);
            eventAggregate.CaptureVenueDetails(venue);
            // Ghi đè tường minh > múi giờ địa điểm > mặc định.
            eventAggregate.SetTimeZone(command.TimeZone ?? venue?.TimeZone);
            if (command.VenueSnapshot is { } snapshot)
            {
                if (command.Mode != Domain.Enums.EventMode.Offline || snapshot.Id != eventAggregate.VenueId)
                    throw new ArgumentException("Venue snapshot must match the offline event venue.");
                eventAggregate.UpdateVenueDetails(snapshot.Name, snapshot.Province, snapshot.District,
                    snapshot.Ward, snapshot.AddressDetail);
            }
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
        }

        var sourceRecord = command.ExternalSource is { } sourceRegistration
            ? CreateSource(sourceRegistration, eventAggregate.Id, command.OrganizationId, command.OrganizerId)
            : null;
        if (sourceRecord is null)
            await _repository.AddEventAsync(eventAggregate, ct);
        else
            await _repository.AddEventWithSourceAsync(eventAggregate, sourceRecord, ct);

        // Gán liên kết ngược OwnerEntityId bên Media (orphan cleanup sau này).
        foreach (var mediaId in new[] { command.BannerMediaId, command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            await _mediaReader.AttachOwnerAsync(
                mediaId,
                "Catalog",
                eventAggregate.Id,
                command.OrganizerId,
                command.OrganizationId,
                ct);
        }

        _logger.LogInformation("Catalog event {EventId} created by organizer {OrganizerId}.",
            eventAggregate.Id, command.OrganizerId);
        return eventAggregate;
    }

    private static CatalogEventSource CreateSource(
        Dtos.ExternalEventSourceRegistration source,
        Guid eventId,
        Guid organizationId,
        Guid importedBy)
        => CatalogEventSource.Create(
            source.Provider.Trim().ToLowerInvariant(),
            source.SourceId.Trim(),
            eventId,
            organizationId,
            source.DatasetId.Trim(),
            source.PayloadSha256.ToLowerInvariant(),
            source.SourceUrl,
            source.SourcePayload,
            source.ResolvedPayload,
            source.EntityManifest,
            importedBy);
}
