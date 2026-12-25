using Ticketing.Core.Contracts.EventAccess;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application;

public sealed record ShowMapReadModel(
    Guid ShowId,
    int Revision,
    int? SourceVenueMapRevision,
    VenueMapDto Map,
    int ConfigRevision = 1,
    int SchemaVersion = 1);

/// <summary>Owns show maps. Writes use the same venue/event lock order as submission.</summary>
public sealed class ShowMapService(
    CatalogDbContext db,
    IMapVersionReader venueMaps,
    IEventTransactionProbe? transactions = null,
    IShowInventoryUsageProbe? inventory = null,
    IMediaReader? media = null,
    IMapSnapshotCreator? snapshots = null,
    EventScope? scope = null)
{
    private readonly EventScope _scope = scope ?? EventScope.Legacy(new CatalogRepository(db));

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ShowMapReadModel?> GetAsync(Guid showId, CancellationToken ct = default)
    {
        var map = await db.ShowMaps.AsNoTracking().AsSplitQuery()
            .FirstOrDefaultAsync(x => x.ShowId == showId, ct);
        if (map is null) return null;
        var configRevision = await db.Shows.Where(x => x.Id == showId)
            .Select(x => x.ConfigRevision).SingleAsync(ct);
        return Read(map, configRevision);
    }

    public async Task<VenueMapDto?> GetMapAsync(Guid showId, CancellationToken ct = default)
        => (await GetAsync(showId, ct))?.Map;

    public async Task<ShowMapReadModel> InitializeFromVenueTemplateAsync(
        Guid showId, Guid actorId, Guid organizationId, CancellationToken ct = default,
        int expectedRevision = 0, bool incrementConfigRevision = true)
    {
        EnsureOrganization(organizationId);
        await using var tx = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var (aggregate, show) = await LockDraftShowAsync(showId, actorId, organizationId, ct);
            await EnsureUnusedAsync(showId, ct);
            var venueId = aggregate.VenueId
                ?? throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Online events cannot use a venue map.");
            // The venue lock also serializes template writes, so image/layout/revision are one snapshot.
            var template = await venueMaps.GetVenueTemplateMapAsync(venueId, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.SeatMapSectionNotFound, "Venue chưa có sơ đồ mẫu.");
            MapSnapshotValidator.Validate(template, venueId);
            await ValidateImageAsync(template, venueId, actorId, organizationId, ct);
            var existing = await db.ShowMaps.AsSplitQuery().FirstOrDefaultAsync(x => x.ShowId == showId, ct);
            CheckRevision(existing, expectedRevision);
            // Re-selecting a template deliberately resets every old assignment in the same transaction.
            await ClearAssignmentsAsync(show.TicketTypes.Where(t => t.SeatMapSectionId != null).ToArray(), ct);
            existing ??= AddMap(showId);
            await PrepareSeatUpdatesAsync(existing, template, ct);
            ReplaceContent(existing, template, checked((int)template.Version));
            await EnsureLegacySnapshotAsync(show, aggregate.Id, template, actorId, organizationId, ct);
            if (incrementConfigRevision) show.IncrementConfigRevision();
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Read(existing, show.ConfigRevision);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<ShowMapReadModel> SaveAsync(
        Guid showId, int expectedRevision, VenueMapDto snapshot,
        Guid actorId, Guid organizationId, CancellationToken ct = default,
        bool incrementConfigRevision = true)
    {
        EnsureOrganization(organizationId);
        await using var tx = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var (aggregate, show) = await LockDraftShowAsync(showId, actorId, organizationId, ct);
            await EnsureUnusedAsync(showId, ct);
            var venueId = aggregate.VenueId
                ?? throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Online events cannot use a venue map.");
            MapSnapshotValidator.Validate(snapshot, venueId);
            await ValidateImageAsync(snapshot, venueId, actorId, organizationId, ct);
            var existing = await db.ShowMaps.AsSplitQuery().FirstOrDefaultAsync(x => x.ShowId == showId, ct);
            CheckRevision(existing, expectedRevision);
            // Preserve valid assignments. Removing/moving a section or seat invalidates its ticket,
            // rather than silently leaving a dangling FK or an inactive seat allocated.
            var invalid = show.TicketTypes.Where(t => t.SeatMapSectionId is { } sectionId
                && !snapshot.IsTicketCapacityValid(sectionId, t.Capacity,
                    t.SeatAllocations.Select(a => a.SeatDefinitionId).ToArray())).ToArray();
            await ClearAssignmentsAsync(invalid, ct);
            existing ??= AddMap(showId);
            await PrepareSeatUpdatesAsync(existing, snapshot, ct);
            ReplaceContent(existing, snapshot, existing.SourceVenueMapRevision);
            await EnsureLegacySnapshotAsync(show, aggregate.Id, snapshot, actorId, organizationId, ct);
            if (incrementConfigRevision) show.IncrementConfigRevision();
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Read(existing, show.ConfigRevision);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw new ConflictException(BusinessErrorCodes.MapVersionConflict, "Map show đã thay đổi; tải lại trước khi lưu.");
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task ResetForVenueChangeAsync(Event aggregate, CancellationToken ct = default)
    {
        if (aggregate.Status != EventStatus.Draft)
            throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Chỉ thay map khi sự kiện còn Nháp.");
        foreach (var show in aggregate.Shows)
        {
            await EnsureUnusedAsync(show.Id, ct);
            await ClearAssignmentsAsync(show.TicketTypes.Where(t => t.SeatMapSectionId != null).ToArray(), ct);
            var map = await db.ShowMaps.SingleOrDefaultAsync(m => m.ShowId == show.Id, ct);
            if (map is not null) db.ShowMaps.Remove(map);
            show.ClearMapVersion();
            show.IncrementConfigRevision();
        }
        await db.SaveChangesAsync(ct);
    }

    public ShowMapReadModel CopyForDuplicate(ShowMapReadModel source, Guid targetShowId, Guid targetVenueId)
    {
        MapSnapshotValidator.Validate(source.Map, targetVenueId);
        var copy = AddMap(targetShowId);
        ReplaceContent(copy, source.Map, source.SourceVenueMapRevision);
        return Read(copy);
    }

    // The legacy frontend resolves a real immutable map version. Inventory and booking
    // continue to read the show-owned map; this pointer is only its compatibility projection.
    public async Task EnsureLegacySnapshotAsync(Show show, Guid eventId, VenueMapDto snapshot,
        Guid actorId, Guid organizationId, CancellationToken ct = default)
    {
        if (show.MapVersionId is { } currentId
            && MapSnapshotEquivalence.AreEquivalent(await venueMaps.GetMapAsync(currentId, ct), snapshot))
            return;
        if (snapshots is null)
        {
            show.ClearMapVersion();
            return;
        }
        var versionId = await snapshots.CreateSnapshotAsync(snapshot.VenueId, actorId, organizationId,
            Guid.NewGuid(), snapshot, eventId, ct);
        show.AssignMapVersion(versionId);
    }

    public async Task<Show> AssignLegacySnapshotAsync(Guid showId, Guid versionId,
        Guid actorId, Guid organizationId, CancellationToken ct = default)
    {
        EnsureOrganization(organizationId);
        await using var tx = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var (aggregate, show) = await LockDraftShowAsync(showId, actorId, organizationId, ct);
            await EnsureUnusedAsync(showId, ct);
            var venueId = aggregate.VenueId
                ?? throw new ValidationException(BusinessErrorCodes.SeatMapSectionNotFound, "Online events cannot use a venue map.");
            var snapshot = await venueMaps.GetMapAsync(versionId, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.SeatMapSectionNotFound, "Map version not found.");
            MapSnapshotValidator.Validate(snapshot, venueId);
            if (snapshot.Version != await venueMaps.GetLiveRevisionAsync(venueId, ct))
                throw new ConflictException(BusinessErrorCodes.MapVersionConflict,
                    "Bản đồ live đã thay đổi; hãy tạo lại snapshot trước khi gán.");
            await ValidateImageAsync(snapshot, venueId, actorId, organizationId, ct);
            var existing = await db.ShowMaps.AsSplitQuery().FirstOrDefaultAsync(x => x.ShowId == showId, ct);
            if (show.MapVersionId == versionId && existing is not null
                && MapSnapshotEquivalence.AreEquivalent(ReadValidated(existing), snapshot))
                return show;
            var invalid = show.TicketTypes.Where(t => t.SeatMapSectionId is { } sectionId
                && !snapshot.IsTicketCapacityValid(sectionId, t.Capacity,
                    t.SeatAllocations.Select(a => a.SeatDefinitionId).ToArray())).ToArray();
            await ClearAssignmentsAsync(invalid, ct);
            existing ??= AddMap(showId);
            await PrepareSeatUpdatesAsync(existing, snapshot, ct);
            ReplaceContent(existing, snapshot, null);
            show.AssignMapVersion(versionId);
            // Legacy clients only consume MapVersionId from this response. Preserve
            // their ConfigRevision contract; new map endpoints advance both revisions.
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return show;
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }

    private ShowMap AddMap(Guid showId)
    {
        var map = ShowMap.Create(showId, null, "{}");
        db.ShowMaps.Add(map);
        return map;
    }

    private async Task ClearAssignmentsAsync(IReadOnlyCollection<TicketType> tickets, CancellationToken ct)
    {
        if (tickets.Count == 0) return;
        // Delete dependents before changing the nullable ticket/section principal key.
        foreach (var ticket in tickets) ticket.ReplaceSeatAllocations([]);
        await db.SaveChangesAsync(ct);
        foreach (var ticket in tickets) ticket.ClearMapAssignment();
        await db.SaveChangesAsync(ct);
    }

    private async Task PrepareSeatUpdatesAsync(ShowMap map, VenueMapDto snapshot, CancellationToken ct)
    {
        var nextSeats = snapshot.Sections.SelectMany(section => section.Rows.SelectMany(row =>
            row.Seats.Select(seat => new { seat.Id, SectionId = section.Id, row.RowLabel, seat.SeatNumber })))
            .ToDictionary(s => s.Id);
        // SectionId is part of a referenced alternate key and cannot be changed in a
        // tracked EF entity. Delete moved seats first, after invalid bindings were cleared.
        var moved = map.Seats.Where(s => nextSeats.TryGetValue(s.SeatId, out var next)
            && next.SectionId != s.SectionId).Select(s => s.SeatId).ToHashSet();
        map.RemoveSeats(moved);
        var staged = false;
        foreach (var seat in map.Seats)
        {
            if (!nextSeats.TryGetValue(seat.SeatId, out var next)
                || (seat.RowLabel == next.RowLabel && seat.SeatNumber == next.SeatNumber)) continue;
            // Temporary labels allow A-1 <-> A-2 swaps without transient unique-index conflicts.
            seat.UpdateFrom(ShowMapSeat.Create(map.ShowId, seat.SeatId, seat.SectionId,
                $"__edit_{seat.SeatId:N}", seat.SeatNumber, seat.IsActive));
            staged = true;
        }
        if (moved.Count > 0 || staged) await db.SaveChangesAsync(ct);
    }

    private async Task ValidateImageAsync(VenueMapDto snapshot, Guid venueId,
        Guid actorId, Guid organizationId, CancellationToken ct)
    {
        if (media is null || string.IsNullOrEmpty(snapshot.MapImageUrl)) return;
        const string prefix = "/api/media/";
        const string suffix = "/download";
        var url = snapshot.MapImageUrl;
        if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParse(url[prefix.Length..^suffix.Length], out var mediaId)
            || mediaId == Guid.Empty
            || !await media.ExistsImageAsync(mediaId, "MapDefinition", actorId, organizationId, venueId, ct))
            throw new ValidationException(BusinessErrorCodes.ValidationError,
                "Ảnh sơ đồ phải là media nội bộ đã sẵn sàng và thuộc địa điểm của show.");
        await media.AttachOwnerAsync(mediaId, "MapDefinition", venueId, actorId, organizationId, ct);
    }

    private async Task EnsureUnusedAsync(Guid showId, CancellationToken ct)
    {
        if ((transactions is not null && await transactions.HasTransactionsAsync([showId], ct))
            || (inventory is not null && await inventory.HasInventoryAsync(showId, ct)))
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable,
                "Show đã phát sinh inventory/order; cần đối soát dữ liệu trước khi sửa hoặc thay map.");
    }

    private static void CheckRevision(ShowMap? existing, int expectedRevision)
    {
        if (expectedRevision < 0 || (existing?.Revision ?? 0) != expectedRevision)
            throw new ConflictException(BusinessErrorCodes.MapVersionConflict, "Map show đã thay đổi; tải lại trước khi lưu.");
    }

    private static void EnsureOrganization(Guid organizationId)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
    }

    internal static void ReplaceContent(ShowMap map, VenueMapDto snapshot, int? sourceRevision)
    {
        var now = DateTime.UtcNow;
        snapshot = snapshot with { Version = map.Revision + 1, UpdatedAt = now };
        var images = new List<ShowMapImage>();
        if (snapshot.MapImageUrl is { Length: > 0 } url)
            images.Add(ShowMapImage.Create(map.ShowId,
                map.Images.FirstOrDefault()?.ImageId ?? Guid.NewGuid(), url, snapshot.MapImageRotation, 0));
        var sections = snapshot.Sections.Select(section => ShowMapSection.Create(
            map.ShowId, section.Id, section.Name,
            section.Type == (int)MapSectionType.Ga ? "Ga" : "Seated", section.GaCapacity));
        var seats = snapshot.Sections.SelectMany(section => section.Rows.SelectMany(row =>
            row.Seats.Select(seat => ShowMapSeat.Create(map.ShowId, seat.Id, section.Id,
                row.RowLabel, seat.SeatNumber, seat.IsActive))));
        map.ReplaceContent(JsonSerializer.Serialize(snapshot, JsonOptions), sourceRevision, images, sections, seats, now);
    }

    private async Task<(Event Aggregate, Show Show)> LockDraftShowAsync(
        Guid showId, Guid actorId, Guid organizationId, CancellationToken ct)
    {
        var info = await (from candidate in db.Shows.AsNoTracking()
                          join ev in db.Events.AsNoTracking() on candidate.EventId equals ev.Id
                          where candidate.Id == showId
                          select new { ev.Id, ev.VenueId }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {showId} not found.");
        if (db.Database.IsRelational())
        {
            if (info.VenueId is { } venueId)
                await db.Venues.FromSqlInterpolated($"SELECT * FROM venues WHERE \"Id\" = {venueId} FOR UPDATE")
                    .AsNoTracking().SingleAsync(ct);
            await db.Events.FromSqlInterpolated($"SELECT * FROM events WHERE \"Id\" = {info.Id} FOR UPDATE")
                .AsNoTracking().SingleAsync(ct);
        }
        // Read state under the lock even when this DbContext tracked a preflight aggregate.
        var current = await db.Events.AsNoTracking().SingleAsync(e => e.Id == info.Id, ct);
        await _scope.EnsureAsync(current, actorId, organizationId, EventPermissions.MapsEdit, ct);
        if (current.Status != EventStatus.Draft)
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Map show chỉ sửa được khi sự kiện còn Nháp.");
        if (current.VenueId != info.VenueId)
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, "Venue đã thay đổi; tải lại trước khi sửa map.");
        var aggregate = await db.Events.Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
            .ThenInclude(t => t.SeatAllocations).SingleAsync(e => e.Id == info.Id, ct);
        var show = aggregate.Shows.Single(s => s.Id == showId);
        if (db.Database.IsRelational() && db.Entry(show).State == EntityState.Unchanged)
            await db.Entry(show).ReloadAsync(ct);
        if (show.Status != ShowStatus.Scheduled)
            throw new ConflictException(BusinessErrorCodes.ShowNotEditable, $"Không thể sửa map ở trạng thái {show.Status}.");
        return (current, show);
    }

    internal static ShowMapReadModel Read(ShowMap map, int configRevision = 1)
        => new(map.ShowId, map.Revision, map.SourceVenueMapRevision, ReadValidated(map), configRevision, map.SchemaVersion);

    internal static VenueMapDto ReadValidated(ShowMap map)
    {
        var snapshot = JsonSerializer.Deserialize<VenueMapDto>(map.SnapshotJson, JsonOptions)
            ?? throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Show map snapshot is empty.");
        MapSnapshotValidator.Validate(snapshot);
        var sections = snapshot.Sections.Select(s => (s.Id, s.Name, Type: s.Type == 0 ? "Ga" : "Seated", s.GaCapacity))
            .OrderBy(s => s.Id);
        var storedSections = map.Sections.Select(s => (Id: s.SectionId, s.Name, s.Type, s.GaCapacity)).OrderBy(s => s.Id);
        var seats = snapshot.Sections.SelectMany(s => s.Rows.SelectMany(r => r.Seats.Select(seat =>
            (seat.Id, SectionId: s.Id, r.RowLabel, seat.SeatNumber, seat.IsActive)))).OrderBy(s => s.Id);
        var storedSeats = map.Seats.Select(s => (Id: s.SeatId, s.SectionId, s.RowLabel, s.SeatNumber, s.IsActive)).OrderBy(s => s.Id);
        var images = map.Images.OrderBy(i => i.DisplayOrder).ToArray();
        var imagesMatch = string.IsNullOrEmpty(snapshot.MapImageUrl) ? images.Length == 0
            : images.Length == 1 && images[0].ImageUrl == snapshot.MapImageUrl
                && images[0].Rotation == snapshot.MapImageRotation && images[0].DisplayOrder == 0;
        if (map.SchemaVersion != 1 || !sections.SequenceEqual(storedSections)
            || !seats.SequenceEqual(storedSeats) || !imagesMatch)
            throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "JSON và bảng quan hệ của map show không khớp; cần đối soát trước khi tiếp tục.");
        return snapshot;
    }
}
