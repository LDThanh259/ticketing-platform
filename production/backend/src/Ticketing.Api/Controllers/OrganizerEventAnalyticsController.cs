using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Admission.Application;
using Ticketing.Booking.Application.Queries;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using RequirePermissionAttribute = Ticketing.Identity.RequirePermissionAttribute;
using Ticketing.Infrastructure.Auth;
using Ticketing.Inventory.Application;
using Ticketing.Payment.Application;

namespace Ticketing.Api.Controllers;

/// <summary>
/// Organizer analytics composed from module-owned read queries. Event ownership is resolved
/// before show IDs are passed as the capability scope to each module.
/// </summary>
[ApiController]
[Route("api/catalog/events/mine/{eventId:guid}")]
[Produces("application/json")]
public sealed class OrganizerEventAnalyticsController(
    OrganizerEventQueries eventQueries,
    OrganizerInventoryQueries inventory,
    OrganizerOrderQueries orders,
    OrganizerRefundQueries payments,
    OrganizerCheckInQueries checkIns,
    IOrganizationStaffDirectory staffDirectory,
    ICurrentUserContext currentUser,
    IOrgPermissionEvaluator permissions,
    IAuditLogService auditLog,
    EventScope? eventScope = null) : ControllerBase
{
    private const string AttendeeEmailReadPermission = "catalog.events.attendees.email.read";

    [EventPermission(EventPermissions.ReportsOperationsRead)]
    [HttpGet("inventory")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerInventoryReportDto>>> GetInventory(
        Guid eventId, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var live = await inventory.GetByShowIdsAsync(scope.ShowIds, ct);
        var byType = live.ToDictionary(x => (x.ShowId, x.TicketTypeId));
        var rows = scope.Event.Shows
            .OrderBy(show => show.StartAt)
            .SelectMany(show => show.TicketTypes.Select(type =>
            {
                var hasInventory = byType.TryGetValue((show.Id, type.Id), out var current);
                return new OrganizerTicketInventoryDto(
                    show.Id,
                    show.StartAt,
                    type.Id,
                    type.Name,
                    type.Price,
                    type.Currency,
                    type.Capacity,
                    hasInventory,
                    current?.Capacity,
                    current?.Sold,
                    current?.Held,
                    current?.Available,
                    current?.Blocked,
                    type.SaleStartAt,
                    type.SaleEndAt,
                    type.Status);
            }))
            .ToArray();

        return Ok(ApiResponse<OrganizerInventoryReportDto>.Ok(new OrganizerInventoryReportDto(
            Header(scope.Event), DateTime.UtcNow, rows)));
    }

    [EventPermission(EventPermissions.ReportsOperationsRead)]
    [HttpGet("reports/timeseries")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerSalesTimeseriesDto>>> GetSalesTimeseries(
        Guid eventId, string range = "30d", string? tz = null, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        // tz bỏ trống = múi giờ của sự kiện; "UTC" giữ hành vi cũ cho client chưa cập nhật.
        var timeZoneId = string.IsNullOrWhiteSpace(tz) ? scope.Event.TimeZone : tz.Trim();
        if (!global::Ticketing.Catalog.Domain.EventTimeZone.IsValid(timeZoneId))
            throw new BadHttpRequestException("tz must be an IANA time zone.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var now = DateTime.UtcNow;
        var localToday = TimeZoneInfo.ConvertTimeFromUtc(now, zone).Date;
        DateTime LocalMidnightUtc(int daysBack) => TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(localToday.AddDays(-daysBack), DateTimeKind.Unspecified), zone);
        var normalizedRange = range.Trim().ToLowerInvariant();
        var from = normalizedRange switch
        {
            "7d" => LocalMidnightUtc(6),
            "30d" => LocalMidnightUtc(29),
            "all" => (DateTime?)null,
            _ => throw new BadHttpRequestException("range must be 7d, 30d, or all.")
        };
        var window = new OrganizerWindowDto(from, DateTime.SpecifyKind(now, DateTimeKind.Utc)) { TimeZone = timeZoneId };
        var rows = await orders.GetSalesByLocalDayAsync(scope.ShowIds, window.From, window.ToExclusive, zone, ct);

        return Ok(ApiResponse<OrganizerSalesTimeseriesDto>.Ok(new OrganizerSalesTimeseriesDto(
            window,
            scope.Event.Currency,
            "day",
            [.. rows.Select(row => new OrganizerSalesDayDto(
                row.DateUtc, row.PaidOrders, row.TicketsSold, row.GrossRevenueMinor))])));
    }

    [EventPermission(EventPermissions.ReportsOperationsRead)]
    [HttpGet("orders/recent")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerRecentOrdersDto>>> GetRecentOrders(
        Guid eventId, int limit = 5, bool includeBuyerEmail = false, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var includeFullEmail = includeBuyerEmail && await CanReadEmailsAsync(scope.Event.Id, scope.UserId, scope.OrganizationId, ct);
        if (includeBuyerEmail && !includeFullEmail)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden,
                $"Full buyer emails require {AttendeeEmailReadPermission}.");

        if (includeFullEmail)
        {
            await auditLog.WriteAsync(new AuditLogEntry(
                Guid.NewGuid(), scope.UserId, "catalog.organizer.recent_orders.read_full_email",
                "event_orders", eventId.ToString("D"),
                AuditLog.Metadata(("organizationId", scope.OrganizationId), ("limit", Math.Clamp(limit, 1, 10))),
                HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers["User-Agent"].ToString(),
                DateTime.UtcNow), ct);
        }

        // The controller masks the value before returning it unless full-email permission passed.
        var rows = await orders.ListRecentAsync(scope.ShowIds, limit, includeBuyerEmail: true, ct);
        var providers = await payments.GetProviderByOrderIdsAsync(
            [.. rows.Select(row => row.OrderId)], ct);

        return Ok(ApiResponse<OrganizerRecentOrdersDto>.Ok(new OrganizerRecentOrdersDto(
            [.. rows.Select(row => new OrganizerRecentOrderDto(
                row.ShowId,
                row.ShowStartAt ?? scope.Event.Shows.FirstOrDefault(show => show.Id == row.ShowId)?.StartAt,
                row.Status.ToString(),
                row.AmountMinor,
                row.Currency,
                row.TicketQuantity,
                row.CreatedAt,
                row.PaidAt,
                includeFullEmail ? row.BuyerEmail : MaskEmail(row.BuyerEmail),
                providers.GetValueOrDefault(row.OrderId)))],
            Math.Clamp(limit, 1, 10),
            includeFullEmail)));
    }

    [EventPermission(EventPermissions.ReportsOperationsRead)]
    [HttpGet("checkin/summary")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerCheckInOperationsDto>>> GetCheckInSummary(
        Guid eventId, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var capturedAt = DateTime.UtcNow;
        var summary = await checkIns.GetOperationsSummaryAsync(scope.ShowIds, capturedAt, ct);
        var staffNames = (await staffDirectory.ListActiveAsync(scope.OrganizationId, ct))
            .Where(staff => !string.IsNullOrWhiteSpace(staff.DisplayName))
            .ToDictionary(staff => staff.UserId, staff => staff.DisplayName!.Trim());
        var namedStaffCounts = summary.ByStaff
            .Where(staff => staffNames.ContainsKey(staff.StaffUserId))
            .GroupBy(staff => staffNames[staff.StaffUserId], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        var repeatedNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var anonymousStaffNumber = 0;
        var byStaff = summary.ByStaff.Select(staff =>
        {
            if (!staffNames.TryGetValue(staff.StaffUserId, out var name))
                return new OrganizerStaffCheckInDto($"Nhân viên {++anonymousStaffNumber}", staff.CheckedInCount);

            var label = name;
            if (namedStaffCounts[name] > 1)
                label = $"{name} · {repeatedNames[name] = repeatedNames.GetValueOrDefault(name) + 1}";
            return new OrganizerStaffCheckInDto(label, staff.CheckedInCount);
        }).ToArray();

        return Ok(ApiResponse<OrganizerCheckInOperationsDto>.Ok(new OrganizerCheckInOperationsDto(
            capturedAt,
            summary.ConfiguredGateCount,
            summary.ActiveGateCount,
            summary.AssignedStaffCount,
            summary.FailedScansLast7Days,
            summary.DuplicateScansLast7Days,
            7,
            [.. summary.ByGate.Select(g => new OrganizerGateCheckInDto(
                g.GateId, g.Code, g.Name, g.Active, g.CheckedInCount))],
            [.. summary.ByHourLast24Hours.Select(h => new OrganizerCheckInHourDto(h.HourUtc, h.CheckedInCount))],
            byStaff,
            [.. summary.ByOutcomeLast7Days.Select(x => new OrganizerCheckInOutcomeDto(x.Outcome, x.ScanCount))])));
    }

    /// <summary>
    /// Việc còn thiếu trước ngày diễn, tính ở server để FE không tự ghép luật nghiệp vụ từ nhiều API.
    /// </summary>
    [EventPermission(EventPermissions.ReportsOperationsRead)]
    [HttpGet("readiness")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerEventReadinessDto>>> GetReadiness(
        Guid eventId, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var now = DateTime.UtcNow;
        var items = BuildReadiness(scope.Event, now, null);
        if (scope.Event.Mode == global::Ticketing.Catalog.Domain.Enums.EventMode.Offline)
        {
            var activeShowIds = scope.Event.Shows
                .Where(show => show.Status != global::Ticketing.Catalog.Domain.Enums.ShowStatus.Cancelled)
                .Select(show => show.Id).ToArray();
            var summary = await checkIns.GetOperationsSummaryAsync(activeShowIds, now, ct);
            items = BuildReadiness(scope.Event, now, (summary.ActiveGateCount, summary.AssignedStaffCount));
        }
        return Ok(ApiResponse<OrganizerEventReadinessDto>.Ok(new OrganizerEventReadinessDto(
            scope.Event.Id, scope.Event.StartAt, items.Count(item => item.Done), items)));
    }

    /// <summary>Luật readiness thuần (không I/O) để test được riêng.</summary>
    internal static IReadOnlyList<OrganizerReadinessItemDto> BuildReadiness(
        EventDto e, DateTime now, (int ActiveGates, int AssignedStaff)? admission)
    {
        var shows = e.Shows.Where(show => show.Status != global::Ticketing.Catalog.Domain.Enums.ShowStatus.Cancelled).ToArray();
        var items = new List<OrganizerReadinessItemDto>
        {
            new("published", e.Status == global::Ticketing.Catalog.Domain.Enums.EventStatus.Published),
        };
        // Có ít nhất một hạng vé còn bán được: chưa đóng/hết, còn sức chứa, hạn bán chưa qua.
        var sellable = shows.SelectMany(show => show.TicketTypes).Count(type =>
            type.Status is global::Ticketing.Catalog.Domain.Enums.TicketTypeStatus.Scheduled or global::Ticketing.Catalog.Domain.Enums.TicketTypeStatus.OnSale
            && type.Capacity > 0 && type.SaleEndAt > now);
        items.Add(new("ticketsOnSale", sellable > 0, sellable));
        var mappedShows = shows.Where(show => show.TicketTypes.Any(type => type.SalesMode == global::Ticketing.Catalog.Domain.Enums.TicketSalesMode.Mapped)).ToArray();
        if (mappedShows.Length > 0)
        {
            var assigned = mappedShows.Count(show => show.MapVersionId is not null);
            items.Add(new("seatMap", assigned == mappedShows.Length, assigned, mappedShows.Length));
        }
        if (admission is var (gates, staff))
        {
            items.Add(new("gates", gates > 0, gates));
            items.Add(new("staff", staff > 0, staff));
        }
        return items;
    }

    private sealed record Scope(
        EventDto Event,
        Guid[] ShowIds,
        Guid UserId,
        Guid OrganizationId);

    private async Task<Scope> ResolveAsync(Guid eventId, CancellationToken ct)
    {
        var userId = currentUser.UserId
            ?? throw new UnauthorizedException(BusinessErrorCodes.Unauthorized, "Authenticated user id is required.");
        var organizationId = OrganizationContext.TryRead(HttpContext)
            ?? throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (eventScope?.MembershipEnabled == true)
            await eventScope.AuthorizeAsync(eventId, userId, organizationId, EventPermissions.ReportsOperationsRead, ct);
        var eventDto = await eventQueries.GetMyEventAsync(eventId, userId, organizationId, ct);
        return new Scope(eventDto, [.. eventDto.Shows.Select(show => show.Id)], userId, organizationId);
    }

    private static OrganizerEventHeaderDto Header(EventDto e) => new(
        e.Id, e.Title, e.Status, e.Currency, e.StartAt, e.EndAt, e.Shows.Count, e.TimeZone);

    /// <summary>Như báo cáo người tham dự: quyền tổ chức, hoặc quyền cấp sự kiện khi flag bật.</summary>
    private async Task<bool> CanReadEmailsAsync(Guid eventId, Guid userId, Guid organizationId, CancellationToken ct) =>
        await permissions.HasPermissionAsync(userId, AttendeeEmailReadPermission, organizationId, ct)
        || (eventScope?.MembershipEnabled == true
            && await eventScope.CanAsync(eventId, userId, EventPermissions.AttendeesEmailRead, ct));

    private static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        return at <= 0 || at == email.Length - 1 ? "***" : $"{email[0]}***{email[at..]}";
    }
}
