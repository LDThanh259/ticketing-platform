using System.Text.Json;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

public sealed class ImportSourcesService(ICatalogRepository repository, IMediaReader media)
{
    public Task<List<string>> LookupAsync(string[] ids, CancellationToken ct = default)
    {
        if (ids.Length is 0 or > 1000 || ids.Any(id => !ExternalSourceRegistrationValidator.ValidId(id)))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Expected 1 to 1000 Ticketbox IDs.");
        return repository.RegisteredTicketboxIdsAsync(ids, ct);
    }

    private async Task<CatalogEventSource?> OwnedAsync(string provider, string id, Guid org, Guid actor, CancellationToken ct)
    {
        var source = await repository.GetImportSourceAsync(provider.Trim().ToLowerInvariant(), id.Trim(), org, ct);
        return source?.Event.OrganizerId == actor && source.Event.OrganizationId == org ? source : null;
    }

    public async Task<ImportSourceState?> GetAsync(
        string provider, string id, Guid org, Guid actor, CancellationToken ct = default)
    {
        var source = await OwnedAsync(provider, id, org, actor, ct);
        return source is null ? null : ToState(source);
    }

    public async Task<ImportSourceState> CompleteAsync(
        string provider, string id, Guid eventId, Guid org, Guid actor, CancellationToken ct = default)
    {
        var initial = await OwnedAsync(provider, id, org, actor, ct);
        if (initial is null || initial.EventId != eventId)
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Import source was not found.");

        ImportSourceState? result = null;
        await repository.CommitEventAsync(eventId, initial.Event.VenueId, async current =>
        {
            var source = await OwnedAsync(provider, id, org, actor, ct);
            if (source is null || current is null || source.EventId != current.Id)
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Import source was not found.");
            if (source.Status == "unverified" || current.Status != EventStatus.Draft)
                throw new ConflictException(BusinessErrorCodes.Conflict, "Only registered API drafts can be completed.");

            using var doc = JsonDocument.Parse(source.EntityManifestJson);
            var expected = doc.RootElement.GetProperty("shows").EnumerateArray()
                .ToDictionary(s => s.GetProperty("id").GetGuid(), s => s.GetProperty("tickets").EnumerateArray()
                    .Select(t => t.GetProperty("id").GetGuid()).ToHashSet());
            if (current.Shows.Count != expected.Count || current.Shows.Any(show =>
                    !expected.TryGetValue(show.Id, out var ids) || !ids.SetEquals(show.TicketTypes.Select(t => t.Id))))
                throw new ConflictException(BusinessErrorCodes.Conflict, "Shows or tickets differ from the registered manifest.");

            foreach (var asset in new[] { current.BannerMediaId, current.BannerMobileMediaId, current.OrganizerLogoMediaId }.OfType<Guid>())
                if (!await media.ExistsImageAsync(asset, "Catalog", actor, org, eventId, ct))
                    throw new ConflictException(BusinessErrorCodes.MediaBannerNotFound, "Media is unavailable.");
            if (current.BannerMediaId is null)
                throw new ConflictException(BusinessErrorCodes.MediaBannerNotFound, "Banner is missing.");
            source.MarkComplete();
            result = ToState(source);
        }, (_, _, _) => Task.CompletedTask, ct);
        return result!;
    }

    private static ImportSourceState ToState(CatalogEventSource source)
    {
        using var raw = JsonDocument.Parse(source.SourcePayloadJson);
        using var resolved = JsonDocument.Parse(source.ResolvedPayloadJson);
        using var manifest = JsonDocument.Parse(source.EntityManifestJson);
        var actual = new
        {
            eventId = source.EventId,
            shows = source.Event.Shows.OrderBy(show => show.Id).Select(show => new
            {
                id = show.Id,
                tickets = show.TicketTypes.OrderBy(ticket => ticket.Id).Select(ticket => new { id = ticket.Id }).ToArray()
            }).ToArray()
        };
        return new ImportSourceState(
            source.Provider, source.SourceId, source.DatasetId, source.PayloadSha256, source.SourceUrl,
            source.EventId, source.OrganizationId, source.Status, source.ImportedAt, source.UpdatedAt,
            source.CompletedAt, raw.RootElement.Clone(), resolved.RootElement.Clone(), manifest.RootElement.Clone(),
            actual, "unverified", false);
    }
}
