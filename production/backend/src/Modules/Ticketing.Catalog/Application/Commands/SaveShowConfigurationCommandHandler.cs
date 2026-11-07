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

public sealed class SaveShowConfigurationCommandHandler(
    CatalogDbContext db,
    IMapVersionReader mapVersions,
    IMapSnapshotCreator snapshotCreator)
{
    public async Task<SaveShowConfigurationResponse> HandleAsync(
        SaveShowConfigurationCommand command,
        CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            // 1. Khóa hàng sự kiện và địa điểm nếu chạy trên PostgreSQL để tránh race condition (Finding 2)
            var showInfo = await db.Shows
                .Where(s => s.Id == command.ShowId)
                .Select(s => new
                {
                    s.EventId,
                    VenueId = db.Events.Where(e => e.Id == s.EventId).Select(e => e.VenueId).FirstOrDefault()
                })
                .FirstOrDefaultAsync(ct);

            if (showInfo is null)
                throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

            if (db.Database.IsRelational())
            {
                if (showInfo.VenueId.HasValue)
                {
                    await db.Venues
                        .FromSqlInterpolated($"SELECT * FROM venues WHERE \"Id\" = {showInfo.VenueId.Value} FOR UPDATE")
                        .SingleOrDefaultAsync(ct);
                }

                await db.Events
                    .FromSqlInterpolated($"SELECT * FROM events WHERE \"Id\" = {showInfo.EventId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }

            // 2. Tải toàn bộ aggregate sự kiện dưới khóa
            var ev = await db.Events
                .Include(e => e.Shows)
                    .ThenInclude(s => s.TicketTypes)
                        .ThenInclude(t => t.SeatAllocations)
                .FirstOrDefaultAsync(e => e.Id == showInfo.EventId, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

            if (ev.OrganizerId != command.ActorId || ev.OrganizationId != command.OrganizationId)
                throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");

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
                        return BuildResponse(show);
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

            // 7. Xác định sơ đồ chỗ ngồi (Map Snapshot) & Validate toàn vẹn (Finding 4)
            VenueMapDto? resolvedMap = null;
            if (command.MapSnapshot is not null)
            {
                // Xác thực snapshot toàn vẹn trước khi ghi và gắn (Finding 4)
                MapSnapshotValidator.Validate(command.MapSnapshot, ev.VenueId);

                var snapshotKey = command.IdempotencyKey ?? Guid.NewGuid();
                var venueId = ev.VenueId ?? Guid.Empty;
                var versionId = await snapshotCreator.CreateSnapshotAsync(
                    venueId,
                    command.ActorId,
                    command.OrganizationId,
                    snapshotKey,
                    command.MapSnapshot,
                    sourceEventId: ev.Id,
                    ct: ct);

                show.AssignMapVersion(versionId);
                resolvedMap = command.MapSnapshot;
            }
            else if (show.MapVersionId is { } existingVersionId)
            {
                resolvedMap = await mapVersions.GetMapAsync(existingVersionId, ct);
                if (resolvedMap is null)
                {
                    throw new ValidationException(
                        BusinessErrorCodes.SeatMapSectionNotFound,
                        "Bản đồ đã gán cho suất diễn không tồn tại hoặc dữ liệu không hợp lệ.");
                }
            }
            else if (ev.VenueId is { } venueId)
            {
                resolvedMap = await mapVersions.GetVenueTemplateMapAsync(venueId, ct);
                if (resolvedMap is not null)
                {
                    MapSnapshotValidator.Validate(resolvedMap, venueId);

                    var snapshotKey = Guid.NewGuid();
                    var versionId = await snapshotCreator.CreateSnapshotAsync(
                        venueId,
                        command.ActorId,
                        command.OrganizationId,
                        snapshotKey,
                        resolvedMap,
                        sourceEventId: ev.Id,
                        ct: ct);

                    show.AssignMapVersion(versionId);
                }
            }

            VenueMapDto? venueTemplateMap = null;
            if (ev.VenueId is { } vId)
            {
                venueTemplateMap = await mapVersions.GetVenueTemplateMapAsync(vId, ct);
            }

            // 8. Xử lý swap an toàn: Gỡ section tạm thời trên các vé được cấu hình trong transaction (Finding 1)
            foreach (var ticket in show.TicketTypes.Where(t => activeTicketIds.Contains(t.Id)))
            {
                ticket.ConfigureSalesMode(TicketSalesMode.Unconfigured, null);
            }
            await db.SaveChangesAsync(ct);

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
            show.IncrementConfigRevision();
            await db.SaveChangesAsync(ct);

            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            return BuildResponse(show);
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
            if (show.MapVersionId is null) return false;
            var currentMap = await mapVersions.GetMapAsync(show.MapVersionId.Value, ct);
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

    private static SaveShowConfigurationResponse BuildResponse(Show show)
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
            show.MapVersionId,
            show.ConfigRevision,
            show.UpdatedAt,
            ticketDtos);
    }
}
