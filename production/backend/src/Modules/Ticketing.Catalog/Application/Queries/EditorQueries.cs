using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Queries;

public sealed record GetEventEditorQuery(Guid EventId, Guid ActorId, Guid OrganizationId);
public sealed record GetShowPreviewQuery(Guid ShowId, Guid ActorId, Guid OrganizationId);

public sealed class EditorQueries(
    CatalogDbContext db,
    IMapVersionReader mapVersions,
    ShowMapService? showMaps = null,
    EventScope? scope = null)
{
    private readonly EventScope _scope = scope ?? EventScope.Legacy(new CatalogRepository(db));
    private readonly ShowMapService _showMaps = showMaps ?? new ShowMapService(db, mapVersions);
    public async Task<EventEditorDto> GetEventEditorAsync(GetEventEditorQuery query, CancellationToken ct = default)
    {
        if (query.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var ev = await db.Events
            .AsNoTracking()
            .Include(e => e.Shows)
                .ThenInclude(s => s.TicketTypes)
                    .ThenInclude(t => t.SeatAllocations)
            .FirstOrDefaultAsync(e => e.Id == query.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {query.EventId} not found.");

        await _scope.EnsureAsync(ev, query.ActorId, query.OrganizationId, EventPermissions.MapsEdit, ct);

        string? venueName = null;
        VenueMapDto? venueTemplateMap = null;
        if (ev.VenueId is { } venueId)
        {
            var venue = await db.Venues.AsNoTracking().FirstOrDefaultAsync(v => v.Id == venueId, ct);
            venueName = venue?.Name;
            venueTemplateMap = await mapVersions.GetVenueTemplateMapAsync(venueId, ct);
        }

        var serverDraft = await db.EventDrafts
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.EventId == query.EventId, ct);

        var currency = ev.Currency ?? CurrencyCatalog.LegacyDefaultCode;

        var showMapCache = new Dictionary<Guid, ShowMapReadModel>();
        foreach (var show in ev.Shows)
        {
            var showMap = await _showMaps.GetAsync(show.Id, ct);
            if (showMap is not null) showMapCache[show.Id] = showMap;
        }

        var shows = ev.Shows
            .OrderBy(s => s.StartAt)
            .Select(s => new ShowEditorDto(
                s.Id,
                s.StartAt,
                s.EndAt,
                s.Status,
                s.MapVersionId,
                s.ConfigRevision,
                showMapCache.TryGetValue(s.Id, out var showMap) ? showMap.Map : null,
                showMapCache.TryGetValue(s.Id, out var mapped) ? mapped.Revision : null,
                s.TicketTypes
                    .OrderBy(t => t.CreatedAt)
                    .Select(t => t.ToDto(currency))
                    .ToList()))
            .ToList();

        ServerDraftDto? draftDto = null;
        if (serverDraft is not null)
        {
            draftDto = new ServerDraftDto(
                serverDraft.Revision,
                serverDraft.SchemaVersion,
                serverDraft.UpdatedAt,
                serverDraft.UpdatedBy,
                serverDraft.DraftJson);
        }

        return new EventEditorDto(
            ev.Id,
            ev.Title,
            ev.Status.ToString(),
            ev.VenueId,
            venueName,
            venueTemplateMap,
            shows,
            draftDto);
    }

    public async Task<ShowPreviewDto> GetShowPreviewAsync(GetShowPreviewQuery query, CancellationToken ct = default)
    {
        if (query.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var ev = await db.Events
            .AsNoTracking()
            .Include(e => e.Shows)
                .ThenInclude(s => s.TicketTypes)
                    .ThenInclude(t => t.SeatAllocations)
            .FirstOrDefaultAsync(e => e.Shows.Any(s => s.Id == query.ShowId), ct)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {query.ShowId} not found.");

        await _scope.EnsureAsync(ev, query.ActorId, query.OrganizationId, EventPermissions.Read, ct);

        var show = ev.Shows.First(s => s.Id == query.ShowId);

        var issues = new List<string>();
        var isReady = true;

        var showMap = await _showMaps.GetAsync(show.Id, ct);
        VenueMapDto? map = showMap?.Map;
        if (showMap is null && ev.Mode == EventMode.Offline)
        {
            issues.Add("Suất diễn trực tiếp chưa có map riêng hợp lệ (không tồn tại hoặc dữ liệu không hợp lệ).");
            isReady = false;
        }

        var currency = ev.Currency ?? CurrencyCatalog.LegacyDefaultCode;
        var activeTickets = show.TicketTypes
            .Where(t => t.Status != TicketTypeStatus.Closed)
            .ToList();

        if (activeTickets.Count == 0)
        {
            issues.Add("Suất diễn chưa có hạng vé hoạt động.");
            isReady = false;
        }

        foreach (var ticket in activeTickets)
        {
            if (ticket.SalesMode == TicketSalesMode.Unconfigured)
            {
                issues.Add($"Hạng vé \"{ticket.Name}\" chưa được cấu hình chế độ bán.");
                isReady = false;
            }
            else if (ticket.SalesMode == TicketSalesMode.Mapped)
            {
                if (ticket.SeatMapSectionId is null)
                {
                    issues.Add($"Hạng vé \"{ticket.Name}\" thiếu liên kết khu vực sơ đồ.");
                    isReady = false;
                }
                else if (map is null)
                {
                    issues.Add($"Hạng vé \"{ticket.Name}\" được gán khu vực nhưng suất diễn không tải được sơ đồ.");
                    isReady = false;
                }
                else
                {
                    var section = map.Sections.FirstOrDefault(s => s.Id == ticket.SeatMapSectionId.Value);
                    if (section is null)
                    {
                        issues.Add($"Khu vực sơ đồ của hạng vé \"{ticket.Name}\" không tồn tại trong bản đồ của suất.");
                        isReady = false;
                    }
                    else if (section.Type == (int)MapSectionType.Seated)
                    {
                        var activeSeats = section.Rows
                            .SelectMany(r => r.Seats)
                            .Where(s => s.IsActive)
                            .ToList();
                        var activeSeatIds = activeSeats.Select(s => s.Id).ToHashSet();
                        var allocatedSeatIds = ticket.SeatAllocations.Select(a => a.SeatDefinitionId).ToHashSet();

                        if (ticket.Capacity != allocatedSeatIds.Count)
                        {
                            issues.Add($"Số lượng vé của hạng ghế \"{ticket.Name}\" ({ticket.Capacity}) không khớp số ghế được phân bổ ({allocatedSeatIds.Count}).");
                            isReady = false;
                        }

                        if (allocatedSeatIds.Count == 0 || !allocatedSeatIds.IsSubsetOf(activeSeatIds))
                        {
                            issues.Add($"Phân bổ ghế của hạng vé \"{ticket.Name}\" không khớp với danh sách ghế hoạt động trên sơ đồ hiện tại.");
                            isReady = false;
                        }
                    }
                    else if (section.Type == (int)MapSectionType.Ga)
                    {
                        if (ticket.Capacity <= 0)
                        {
                            issues.Add($"Số lượng vé GA cho hạng vé \"{ticket.Name}\" phải lớn hơn 0.");
                            isReady = false;
                        }

                        if (map is not null)
                        {
                            var venueSec = map.Sections.FirstOrDefault(s => s.Id == section.Id)
                                ?? map.Sections.FirstOrDefault(s =>
                                    string.Equals(s.Name, section.Name, StringComparison.OrdinalIgnoreCase));

                            if (venueSec?.GaCapacity is { } limit && limit > 0 && ticket.Capacity > limit)
                            {
                                issues.Add($"Số lượng vé GA của hạng vé \"{ticket.Name}\" ({ticket.Capacity}) vượt quá giới hạn an toàn vật lý của địa điểm ({limit}).");
                                isReady = false;
                            }
                        }
                    }
                }
            }
            else if (ticket.SalesMode == TicketSalesMode.GeneralAdmission)
            {
                if (ticket.Capacity <= 0)
                {
                    issues.Add($"Số lượng vé cho hạng vé \"{ticket.Name}\" phải lớn hơn 0.");
                    isReady = false;
                }
            }
        }

        var tickets = show.TicketTypes
            .OrderBy(t => t.CreatedAt)
            .Select(t =>
            {
                string? sectionName = null;
                if (t.SeatMapSectionId is { } sectionId && map is not null)
                {
                    sectionName = map.Sections.FirstOrDefault(s => s.Id == sectionId)?.Name;
                }

                return new TicketPreviewDto(
                    t.Id,
                    t.Name,
                    t.Price,
                    currency,
                    t.Capacity,
                    t.PlannedCapacity,
                    t.SalesMode,
                    t.SeatMapSectionId,
                    sectionName,
                    t.Status);
            })
            .ToList();

        return new ShowPreviewDto(
            show.Id,
            show.StartAt,
            show.EndAt,
            show.Status,
            show.MapVersionId,
            show.ConfigRevision,
            map,
            showMap?.Revision,
            tickets,
            isReady,
            issues);
    }
}
