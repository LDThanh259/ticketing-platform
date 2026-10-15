using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Admission.Application;
using Ticketing.Booking.Application.Queries;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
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
    ICurrentUserContext currentUser,
    IOrgPermissionEvaluator permissions,
    IAuditLogService auditLog) : ControllerBase
{
    private const string AttendeeEmailReadPermission = "catalog.events.attendees.email.read";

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

    [HttpGet("reports/timeseries")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerSalesTimeseriesDto>>> GetSalesTimeseries(
        Guid eventId, string range = "30d", CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var now = DateTime.UtcNow;
        var today = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc);
        var normalizedRange = range.Trim().ToLowerInvariant();
        var from = normalizedRange switch
        {
            "7d" => today.AddDays(-6),
            "30d" => today.AddDays(-29),
            "all" => (DateTime?)null,
            _ => throw new BadHttpRequestException("range must be 7d, 30d, or all.")
        };
        var window = new OrganizerWindowDto(from, DateTime.SpecifyKind(now, DateTimeKind.Utc));
        var rows = await orders.GetSalesByDayAsync(scope.ShowIds, window.From, window.ToExclusive, ct);

        return Ok(ApiResponse<OrganizerSalesTimeseriesDto>.Ok(new OrganizerSalesTimeseriesDto(
            window,
            scope.Event.Currency,
            "day",
            [.. rows.Select(row => new OrganizerSalesDayDto(
                row.DateUtc, row.PaidOrders, row.TicketsSold, row.GrossRevenueMinor))])));
    }

    [HttpGet("orders/recent")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerRecentOrdersDto>>> GetRecentOrders(
        Guid eventId, int limit = 5, bool includeBuyerEmail = false, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var includeFullEmail = includeBuyerEmail && await permissions.HasPermissionAsync(
            scope.UserId, AttendeeEmailReadPermission, scope.OrganizationId, ct);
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

    [HttpGet("checkin/summary")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerCheckInOperationsDto>>> GetCheckInSummary(
        Guid eventId, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        var capturedAt = DateTime.UtcNow;
        var summary = await checkIns.GetOperationsSummaryAsync(scope.ShowIds, capturedAt, ct);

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
            [.. summary.ByHourLast24Hours.Select(h => new OrganizerCheckInHourDto(h.HourUtc, h.CheckedInCount))])));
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
        var eventDto = await eventQueries.GetMyEventAsync(eventId, userId, organizationId, ct);
        return new Scope(eventDto, [.. eventDto.Shows.Select(show => show.Id)], userId, organizationId);
    }

    private static OrganizerEventHeaderDto Header(EventDto e) => new(
        e.Id, e.Title, e.Status, e.Currency, e.StartAt, e.EndAt, e.Shows.Count);

    private static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        return at <= 0 || at == email.Length - 1 ? "***" : $"{email[0]}***{email[at..]}";
    }
}
