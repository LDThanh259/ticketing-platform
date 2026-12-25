using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record SaveShowConfigurationCommand(
    Guid ShowId,
    int ExpectedShowRevision,
    Guid? IdempotencyKey,
    VenueMapDto? MapSnapshot,
    IReadOnlyList<TicketAssignmentRequest> TicketAssignments,
    Guid ActorId,
    Guid OrganizationId);

public sealed class SaveShowConfigurationCommandHandler
{
    private readonly CatalogDbContext _db;
    private readonly ShowMapService _showMapService;
    private readonly EventScope _scope;

    public SaveShowConfigurationCommandHandler(CatalogDbContext db, ShowMapService showMapService, EventScope? scope = null)
    {
        _db = db;
        _showMapService = showMapService;
        _scope = scope ?? EventScope.Legacy(new CatalogRepository(db));
    }

    public SaveShowConfigurationCommandHandler(
        CatalogDbContext db,
        IMapVersionReader mapVersions,
        object? legacySnapshotCreator)
        : this(db, new ShowMapService(db, mapVersions, snapshots: legacySnapshotCreator as IMapSnapshotCreator))
    {
    }
    public async Task<SaveShowConfigurationResponse> HandleAsync(
        SaveShowConfigurationCommand command,
        CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            // 1. Khóa hàng sự kiện và địa điểm nếu chạy trên PostgreSQL để tránh race condition (Finding 2)
            var showInfo = await _db.Shows
                .Where(s => s.Id == command.ShowId)
                .Select(s => new
                {
                    s.EventId,
                    VenueId = _db.Events.Where(e => e.Id == s.EventId).Select(e => e.VenueId).FirstOrDefault()
                })
                .FirstOrDefaultAsync(ct);

            if (showInfo is null)
                throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

            if (_db.Database.IsRelational())
            {
                if (showInfo.VenueId.HasValue)
                {
                    await _db.Venues
                        .FromSqlInterpolated($"SELECT * FROM venues WHERE \"Id\" = {showInfo.VenueId.Value} FOR UPDATE")
                        .SingleOrDefaultAsync(ct);
                }

                await _db.Events
                    .FromSqlInterpolated($"SELECT * FROM events WHERE \"Id\" = {showInfo.EventId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }

            // 2. Tải toàn bộ aggregate sự kiện dưới khóa
            var ev = await _db.Events
                .Include(e => e.Shows)
                    .ThenInclude(s => s.TicketTypes)
                        .ThenInclude(t => t.SeatAllocations)
                .FirstOrDefaultAsync(e => e.Id == showInfo.EventId, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

            await _scope.EnsureAsync(ev, command.ActorId, command.OrganizationId, EventPermissions.ShowsManage, ct);

            if (ev.Status is EventStatus.Published or EventStatus.Completed or EventStatus.Cancelled or EventStatus.PendingReview)
            {
                throw new ConflictException(
                    BusinessErrorCodes.EventNotEditable,
                    "Sự kiện không ở trạng thái nháp (Draft), không thể thay đổi cấu trúc sơ đồ.");
            }

            var show = ev.Shows.First(s => s.Id == command.ShowId);

            if (show.Status != ShowStatus.Scheduled)
            {
                throw new ConflictException(
                    BusinessErrorCodes.ShowNotEditable,
                    $"Không thể cấu hình suất diễn ở trạng thái {show.Status}.");
            }

            // 3. Kiểm tra Optimistic Concurrency & Idempotent Replay (Finding 2 & Finding 6)
            if (command.ExpectedShowRevision != show.ConfigRevision)
            {
                if (command.IdempotencyKey.HasValue && show.ConfigRevision == command.ExpectedShowRevision + 1)
                {
                    if (await IsMatchingReplayAsync(show, command, ct))
                    {
                        return BuildResponse(show, await _showMapService.GetAsync(show.Id, ct));
                    }
                }

                throw new ConflictException(
                    BusinessErrorCodes.ShowConfigConflict,
                    $"Cấu hình suất diễn đã bị thay đổi bởi người khác (hiện tại: rev {show.ConfigRevision}, kỳ vọng: rev {command.ExpectedShowRevision}).");
            }

            // 4. Validate không trùng ticket ID trong payload
            var assignments = command.TicketAssignments ?? [];
            var duplicateTicketIds = assignments
                .GroupBy(a => a.TicketTypeId)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (duplicateTicketIds.Count > 0)
            {
                throw new ValidationException(
                    BusinessErrorCodes.TicketAssignedMultipleSections,
                    $"Hạng vé {duplicateTicketIds.First()} xuất hiện nhiều lần trong yêu cầu cấu hình.");
            }

            // 5. Kiểm tra vé thuộc suất diễn
            var activeTickets = show.TicketTypes.Where(t => t.Status != TicketTypeStatus.Closed).ToList();
            var activeTicketIds = activeTickets.Select(t => t.Id).ToHashSet();
            foreach (var a in assignments)
            {
                if (!activeTicketIds.Contains(a.TicketTypeId))
                {
                    throw new DomainException(
                        BusinessErrorCodes.InvalidTicketShowMismatch,
                        $"Hạng vé {a.TicketTypeId} không thuộc suất diễn {command.ShowId}.");
                }
            }

            // 6. Kiểm tra toàn bộ vé hoạt động của suất phải có mặt và không được để Unconfigured (Finding 7)
            if (activeTickets.Count == 0)
            {
                throw new ValidationException(
                    BusinessErrorCodes.ValidationError,
                    "Suất diễn chưa có hạng vé hoạt động.");
            }

            if (assignments.Count != activeTickets.Count)
            {
                throw new ValidationException(
                    BusinessErrorCodes.ValidationError,
                    $"Yêu cầu cấu hình phải bao gồm toàn bộ {activeTickets.Count} hạng vé hoạt động của suất diễn.");
            }

            foreach (var a in assignments)
            {
                var ticket = activeTickets.First(t => t.Id == a.TicketTypeId);

                if (!Enum.IsDefined(typeof(TicketSalesMode), a.SalesMode) || a.SalesMode is not (TicketSalesMode.Mapped or TicketSalesMode.GeneralAdmission))
                {
                    if (a.SalesMode == TicketSalesMode.Unconfigured)
                    {
                        throw new ValidationException(
                            BusinessErrorCodes.ValidationError,
                            $"Hạng vé \"{ticket.Name}\" chưa được cấu hình chế độ bán. Bản cấu hình chưa hoàn thiện vui lòng lưu bằng API draft.");
                    }

                    throw new ValidationException(
                        BusinessErrorCodes.ValidationError,
                        $"Chế độ bán {(int)a.SalesMode} của hạng vé \"{ticket.Name}\" không hợp lệ.");
                }

                if (a.OverrideCapacity.HasValue && a.OverrideCapacity.Value <= 0)
                {
                    throw new ValidationException(
                        BusinessErrorCodes.ValidationError,
                        $"Số lượng vé cho hạng vé \"{ticket.Name}\" phải lớn hơn 0.");
                }
            }

            // 6. Validate 1-1: không gán 2 vé vào cùng 1 section trên sơ đồ
            var mappedAssignments = assignments
                .Where(a => a.SalesMode == TicketSalesMode.Mapped)
                .ToList();

            var duplicateSectionIds = mappedAssignments
                .Where(a => a.SectionId.HasValue)
                .GroupBy(a => a.SectionId!.Value)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (duplicateSectionIds.Count > 0)
            {
                throw new ValidationException(
                    BusinessErrorCodes.DuplicateSectionAssignment,
                    $"Khu vực sơ đồ {duplicateSectionIds.First()} được gán cho nhiều hơn một hạng vé trong cùng một suất diễn.");
            }

            // Clear allocations before changing their ticket/section principal keys. The
            // transaction rolls back these intermediate writes if map validation fails.
            foreach (var ticket in activeTickets) ticket.ReplaceSeatAllocations([]);
            await _db.SaveChangesAsync(ct);
            foreach (var ticket in activeTickets) ticket.ConfigureSalesMode(TicketSalesMode.Unconfigured, null);
            await _db.SaveChangesAsync(ct);

            // 7. Show map is the only map source for a show. The venue map is read
            // only to initialize a missing show map; it is never used as a live fallback.
            VenueMapDto? resolvedMap;
            var existingShowMap = await _showMapService.GetAsync(show.Id, ct);
            if (command.MapSnapshot is not null)
            {
                var saved = await _showMapService.SaveAsync(
                    show.Id,
                    existingShowMap?.Revision ?? 0,
                    command.MapSnapshot,
                    command.ActorId,
                    command.OrganizationId,
                    ct, incrementConfigRevision: false);
                resolvedMap = saved.Map;
            }
            else if (existingShowMap is not null)
            {
                resolvedMap = existingShowMap.Map;
            }
            else if (ev.VenueId is { } venueId)
            {
                try
                {
                    var initialized = await _showMapService.InitializeFromVenueTemplateAsync(
                        show.Id, command.ActorId, command.OrganizationId, ct, incrementConfigRevision: false);
                    resolvedMap = initialized.Map;
                }
                catch (NotFoundException)
                {
                    // A draft may be saved before the venue template exists; publishing
                    // still requires a show map and will reject it later.
                    resolvedMap = null;
                }
            }
            else
            {
                resolvedMap = null;
            }

            // GA safety limits come from the show's own copied section, not the venue template.
            VenueMapDto? venueTemplateMap = resolvedMap;
            // 9. Gán cấu hình chính thức cho từng vé
            foreach (var a in assignments)
            {
                var ticket = show.TicketTypes.First(t => t.Id == a.TicketTypeId);

                if (a.SalesMode == TicketSalesMode.Mapped)
                {
                    if (resolvedMap is null)
                    {
                        throw new ValidationException(
                            BusinessErrorCodes.SeatMapSectionNotFound,
                            "Không thể gán hạng vé vào khu vực khi suất diễn chưa có sơ đồ.");
                    }

                    if (a.SectionId is null)
                    {
                        throw new ValidationException(
                            BusinessErrorCodes.ValidationError,
                            $"Hạng vé \"{ticket.Name}\" ở chế độ Mapped bắt buộc phải chỉ định khu vực sơ đồ.");
                    }

                    var section = resolvedMap.Sections.FirstOrDefault(s => s.Id == a.SectionId.Value)
                        ?? throw new ValidationException(
                            BusinessErrorCodes.SeatMapSectionNotFound,
                            $"Khu vực {a.SectionId.Value} không tồn tại trên sơ đồ của suất diễn.");

                    if (section.Type == (int)MapSectionType.Seated)
                    {
                        var activeSeats = section.Rows
                            .SelectMany(r => r.Seats)
                            .Where(s => s.IsActive)
                            .ToList();

                        if (activeSeats.Count == 0)
                        {
                            throw new ValidationException(
                                BusinessErrorCodes.SeatedCapacityMismatch,
                                $"Khu vực ghế cố định \"{section.Name}\" không có ghế nào đang hoạt động.");
                        }

                        ticket.ConfigureSalesMode(TicketSalesMode.Mapped, section.Id);
                        ticket.SetCapacityFromSeatedMap(activeSeats.Count);
                        ticket.ReplaceSeatAllocations(activeSeats.Select(s => s.Id));
                    }
                    else
                    {
                        var targetCapacity = a.OverrideCapacity ?? ticket.Capacity;
                        if (targetCapacity <= 0)
                        {
                            throw new ValidationException(
                                BusinessErrorCodes.ValidationError,
                                $"Số lượng vé GA cho hạng vé \"{ticket.Name}\" phải lớn hơn 0.");
                        }

                        if (venueTemplateMap is not null)
                        {
                            var venueSection = venueTemplateMap.Sections.FirstOrDefault(s => s.Id == section.Id)
                                ?? venueTemplateMap.Sections.FirstOrDefault(s =>
                                    string.Equals(s.Name, section.Name, StringComparison.OrdinalIgnoreCase));

                            if (venueSection?.GaCapacity is { } safetyLimit && safetyLimit > 0)
                            {
                                if (targetCapacity > safetyLimit)
                                {
                                    throw new ValidationException(
                                        BusinessErrorCodes.PhysicalSafetyLimitExceeded,
                                        $"Số lượng vé GA ({targetCapacity}) vượt quá giới hạn an toàn vật lý của địa điểm ({safetyLimit}).");
                                }
                            }
                        }

                        ticket.ConfigureSalesMode(TicketSalesMode.Mapped, section.Id);
                        ticket.SetCapacityBeforePublish(targetCapacity);
                        ticket.ReplaceSeatAllocations([]);
                    }
                }
                else if (a.SalesMode == TicketSalesMode.GeneralAdmission)
                {
                    if (a.OverrideCapacity.HasValue)
                    {
                        if (a.OverrideCapacity.Value <= 0)
                        {
                            throw new ValidationException(
                                BusinessErrorCodes.ValidationError,
                                $"Số lượng vé GA cho hạng vé \"{ticket.Name}\" phải lớn hơn 0.");
                        }

                        ticket.SetCapacityBeforePublish(a.OverrideCapacity.Value);
                    }

                    ticket.ConfigureSalesMode(TicketSalesMode.GeneralAdmission, null);
                    ticket.ReplaceSeatAllocations([]);
                }
            }

            // 10. Tăng ConfigRevision và commit transaction nguyên tử (Finding 1)
            if (resolvedMap is not null)
                await _showMapService.EnsureLegacySnapshotAsync(show, ev.Id, resolvedMap,
                    command.ActorId, command.OrganizationId, ct);
            show.IncrementConfigRevision();
            await _db.SaveChangesAsync(ct);

            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            return BuildResponse(show, await _showMapService.GetAsync(show.Id, ct));
        }
        catch
        {
            if (tx is not null)
            {
                await tx.RollbackAsync(ct);
            }
            throw;
        }
    }

    private async Task<bool> IsMatchingReplayAsync(Show show, SaveShowConfigurationCommand command, CancellationToken ct)
    {
        if (!command.IdempotencyKey.HasValue) return false;

        // Phải đúng là lần tăng revision gần nhất
        if (show.ConfigRevision != command.ExpectedShowRevision + 1) return false;

        // Đối chiếu toàn bộ nội dung bản đồ (Finding 4)
        if (command.MapSnapshot is not null)
        {
            var currentMap = await _showMapService.GetMapAsync(show.Id, ct);
            if (currentMap is null || !MapSnapshotEquivalence.AreEquivalent(currentMap, command.MapSnapshot))
            {
                return false;
            }
        }

        var activeTickets = show.TicketTypes.Where(t => t.Status != TicketTypeStatus.Closed).ToList();
        var assignments = command.TicketAssignments ?? [];

        if (activeTickets.Count != assignments.Count) return false;

        foreach (var a in assignments)
        {
            var ticket = activeTickets.FirstOrDefault(t => t.Id == a.TicketTypeId);
            if (ticket is null) return false;
            if (ticket.SalesMode != a.SalesMode) return false;
            if (ticket.SeatMapSectionId != a.SectionId) return false;
            if (a.OverrideCapacity.HasValue && ticket.Capacity != a.OverrideCapacity.Value) return false;
        }
        return true;
    }

    private SaveShowConfigurationResponse BuildResponse(Show show, ShowMapReadModel? showMap)
    {
        var ticketDtos = show.TicketTypes
            .OrderBy(t => t.CreatedAt)
            .Select(t => new TicketConfigurationResultDto(
                t.Id,
                t.SalesMode,
                t.SeatMapSectionId,
                t.Capacity,
                t.SeatAllocations.Count,
                t.Revision))
            .ToList();

        return new SaveShowConfigurationResponse(
            show.Id,
            showMap?.Revision,
            show.ConfigRevision,
            show.UpdatedAt,
            ticketDtos,
            show.MapVersionId);
    }
}
