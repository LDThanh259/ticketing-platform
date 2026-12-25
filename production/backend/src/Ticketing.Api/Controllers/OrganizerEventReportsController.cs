using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Admission.Application;
using Ticketing.Booking.Application.Queries;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Paging;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auth;
using Ticketing.Payment.Application;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Api.Organizer;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Api.Controllers;

/// <summary>
/// Organizer Center — báo cáo một sự kiện và tổng hợp portfolio của tổ chức hiện tại.
///
/// <para><b>Vì sao nằm ở API host chứ không trong một module.</b> Số liệu nằm ở bốn module
/// khác nhau và không module nào sở hữu hai trong số đó: vé bán ở Ticketing, đơn hàng ở Booking,
/// hoàn tiền ở Payment, check-in ở Admission. <c>ModuleDependencyRules.md</c> cấm Catalog (và
/// mọi module khác) đọc thẳng bảng nội bộ của nhau, nên chỗ hợp lệ để ghép là composition root —
/// nơi vốn đã tham chiếu mọi module.</para>
///
/// <para><b>Ranh giới module vẫn nguyên vẹn:</b> mỗi module chỉ đọc bảng của chính nó và nhận
/// đúng một tham số là tập <c>showIds</c>. Không JOIN xuyên module. <c>showIds</c> chỉ được
/// sinh ra SAU khi đã xác minh event thuộc đúng organizer + organization, nên nó là capability
/// chứ không phải dữ liệu do client chọn.</para>
///
/// <para><b>Actor và organization</b> lấy từ session/header phía server
/// (<see cref="ICurrentUserContext"/>, <see cref="OrganizationContext"/>). Không endpoint nào
/// nhận <c>organizerId</c>/<c>orgId</c> từ body hay query — nhận thì người gọi tự chọn được
/// tổ chức mình được quyền.</para>
/// </summary>
[ApiController]
[Route("api/catalog/events/mine/{eventId:guid}")]
[Produces("application/json")]
public sealed class OrganizerEventReportsController(
    OrganizerEventQueries eventQueries,
    OrganizerTicketQueries tickets,
    OrganizerOrderQueries orders,
    OrganizerRefundQueries refunds,
    OrganizerCheckInQueries checkIns,
    ICurrentUserContext currentUser,
    IOrgPermissionEvaluator permissions,
    IAuditLogService auditLog,
    EventScope? eventScope = null) : ControllerBase
{
    /// <summary>Quyền mở màn hình người tham dự — cũng là quyền cho phép bộ lọc theo email.</summary>
    private const string AttendeeEmailReadPermission = "catalog.events.attendees.email.read";

    /// <summary>Tổng quan portfolio của tổ chức hiện tại; doanh thu được tách theo tiền tệ.</summary>
    [EventPermission(EventPermissions.ReportsOperationsRead, "")]
    [HttpGet("~/api/catalog/events/mine/overview")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerPortfolioOverviewDto>>> GetPortfolioOverview(
        CancellationToken ct)
    {
        var userId = currentUser.UserId
            ?? throw new UnauthorizedException(BusinessErrorCodes.Unauthorized, "Authenticated user id is required.");
        var organizationId = OrganizationContext.TryRead(HttpContext)
            ?? throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var events = await LoadOwnedEventsAsync(userId, organizationId, EventPermissions.ReportsOperationsRead, ct);
        var metrics = await ComputeEventMetricsAsync(events, ct);
        var (ticketTotals, checkInTotals, currencyTotals, refundedByCurrency, portfolioEvents) =
            (metrics.Tickets, metrics.CheckIns, metrics.CurrencyTotals, metrics.RefundedByCurrency, metrics.Events);

        var byCurrency = currencyTotals.Select(pair => new OrganizerPortfolioCurrencyDto(
            pair.Key,
            pair.Value.PaidOrderCount,
            pair.Value.GrossAmountMinor,
            refundedByCurrency.GetValueOrDefault(pair.Key))).ToList();

        return Ok(ApiResponse<OrganizerPortfolioOverviewDto>.Ok(new OrganizerPortfolioOverviewDto(
            events.Count,
            events.Count(e => e.Status == EventStatus.Published),
            ticketTotals.IssuedCount,
            ticketTotals.RevokedCount,
            checkInTotals.CheckedInCount,
            byCurrency.Sum(x => x.PaidOrders),
            byCurrency,
            portfolioEvents)));
    }

    /// <summary>
    /// Chỉ số cho các dòng đang hiển thị của danh sách sự kiện: vé đã phát hành, sức chứa, check-in,
    /// đơn đã trả và doanh thu thuần. Client gửi id của trang hiện tại (tối đa 100) thay vì đọc
    /// <c>/mine/overview</c> cho toàn bộ portfolio. Id không thuộc tổ chức hiện tại bị bỏ qua.
    /// </summary>
    [EventPermission(EventPermissions.ReportsOperationsRead, "")]
    [HttpGet("~/api/catalog/events/mine/metrics")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OrganizerPortfolioEventDto>>>> GetEventMetrics(
        [FromQuery] string? ids, CancellationToken ct)
    {
        var userId = currentUser.UserId
            ?? throw new UnauthorizedException(BusinessErrorCodes.Unauthorized, "Authenticated user id is required.");
        var organizationId = OrganizationContext.TryRead(HttpContext)
            ?? throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var parts = (ids ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var eventIds = new HashSet<Guid>();
        foreach (var part in parts)
        {
            if (!Guid.TryParse(part, out var id))
                throw new ValidationException(BusinessErrorCodes.ValidationError, "ids must be a comma-separated list of event ids.");
            eventIds.Add(id);
        }
        if (eventIds.Count == 0)
            return Ok(ApiResponse<IReadOnlyList<OrganizerPortfolioEventDto>>.Ok([]));

        var events = await FilterAsync(
            await eventQueries.GetMyEventsByIdsAsync(eventIds, userId, organizationId, ct),
            userId, organizationId, EventPermissions.ReportsOperationsRead, ct);
        var metrics = await ComputeEventMetricsAsync(events, ct);
        return Ok(ApiResponse<IReadOnlyList<OrganizerPortfolioEventDto>>.Ok(metrics.Events));
    }

    /// <summary>One server-paged ticket list spanning all of the organizer's events.</summary>
    [EventPermission(EventPermissions.AttendeesRead, "")]
    [HttpGet("~/api/catalog/events/mine/attendees")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.attendees.read")]
    public async Task<ActionResult<ApiResponse<OrganizerPortfolioAttendeePageDto>>> GetPortfolioAttendees(
        Guid? eventId = null, string? status = null, string? q = null,
        int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var userId = currentUser.UserId
            ?? throw new UnauthorizedException(BusinessErrorCodes.Unauthorized, "Authenticated user id is required.");
        var organizationId = OrganizationContext.TryRead(HttpContext)
            ?? throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        if (page < 1 || page > 100000 || pageSize is < 1 or > OrganizerTicketQueries.MaxPageSize || q?.Length > 100)
            return BadRequest();
        var requestedStatus = ParseTicketStatus(status);
        if (!string.IsNullOrWhiteSpace(status) && requestedStatus is null) return BadRequest();

        var events = await LoadOwnedEventsAsync(userId, organizationId, EventPermissions.AttendeesRead, ct);
        var filterEvents = events.Where(e => eventId is null || e.Id == eventId).ToList();
        var showIds = filterEvents.SelectMany(e => e.Shows).Select(s => s.Id).Distinct().ToArray();

        await auditLog.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), userId, "catalog.attendees.read", "organization_event_attendees", organizationId.ToString("D"),
            AuditLog.Metadata(("eventId", eventId), ("page", page), ("pageSize", pageSize), ("status", status)),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers["User-Agent"].ToString(), DateTime.UtcNow), ct);

        var ticketPage = await tickets.ListAsync(showIds, null, requestedStatus, page, pageSize, ct, q);
        var buyers = ticketPage.Items.Count == 0
            ? new Dictionary<Guid, OrganizerOrderQueries.Buyer>()
            : await orders.GetBuyersByOrderItemIdsAsync(
                [.. ticketPage.Items.Select(ticket => ticket.OrderItemId)], includeBuyerEmail: true, ct);
        var checkedIn = ticketPage.Items.Count == 0
            ? new HashSet<Guid>()
            : await checkIns.GetAcceptedTicketIdsAsync([.. ticketPage.Items.Select(ticket => ticket.TicketId)], ct);
        var eventByShow = filterEvents
            .SelectMany(e => e.Shows.Select(show => (show.Id, Event: e, show.StartAt)))
            .ToDictionary(x => x.Id);
        var rows = ticketPage.Items.Select(ticket =>
        {
            var owner = eventByShow[ticket.ShowId];
            var buyer = buyers.GetValueOrDefault(ticket.OrderItemId);
            return new OrganizerPortfolioAttendeeDto(
                ticket.TicketId,
                owner.Event.Id,
                owner.Event.Title,
                ticket.ShowId,
                owner.StartAt,
                ticket.SeatLabel,
                ticket.Status,
                ticket.CreatedAt,
                checkedIn.Contains(ticket.TicketId),
                MaskEmail(buyer?.BuyerEmail));
        }).ToArray();

        return Ok(ApiResponse<OrganizerPortfolioAttendeePageDto>.Ok(new OrganizerPortfolioAttendeePageDto(
            [.. events.Select(e => new OrganizerPortfolioAttendeeEventDto(e.Id, e.Title, e.Status, e.StartAt, e.TimeZone))],
            new PagedResult<OrganizerPortfolioAttendeeDto>(rows, ticketPage.TotalCount, ticketPage.PageNumber, ticketPage.PageSize))));
    }

    // ==========================================
    // Tổng quan
    // ==========================================

    /// <summary>
    /// KPI tổng quan của một sự kiện. Mỗi chỉ số ghi rõ nguồn ở DTO
    /// (<see cref="OrganizerEventOverviewDto"/>); không có chỉ số nào suy từ capacity hay từ
    /// trạng thái client.
    /// </summary>
    [EventPermission(EventPermissions.ReportsOperationsRead)]
    [HttpGet("overview")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerEventOverviewDto>>> GetOverview(
        Guid eventId, DateTime? from = null, DateTime? to = null, string? tz = null, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, EventPermissions.ReportsOperationsRead, ct);
        var window = ResolveWindow(from, to, tz, scope.Event);
        var showIds = scope.ShowIds;

        var ticketTotals = await tickets.GetTotalsAsync(showIds, ct);
        var orderTotals = await orders.GetTotalsAsync(showIds, window.From, window.ToExclusive, scope.Event.Currency, ct);
        var checkInTotals = await checkIns.GetTotalsAsync(showIds, ct);
        var money = await ReadMoneyAsync(showIds, window, ct);
        var byTicketType = await orders.GetTicketTypeTotalsAsync(showIds, window.From, window.ToExclusive, ct);

        return Ok(ApiResponse<OrganizerEventOverviewDto>.Ok(new OrganizerEventOverviewDto(
            Header(scope.Event),
            window,
            ticketTotals.IssuedCount,
            ticketTotals.RevokedCount,
            orderTotals.PaidOrderCount,
            money.Gross,
            money.Refunded,
            checkInTotals.CheckedInCount,
            orderTotals.Currency,
            BuildShowBreakdown(scope.Event.Shows, ticketTotals, orderTotals, checkInTotals, money),
            [.. byTicketType.Select(item => new OrganizerTicketTypeTotalDto(
                item.TicketTypeId,
                item.ShowId,
                ResolveTicketTypeName(scope.Event.Shows, item.ShowId, item.TicketTypeId),
                item.TicketQuantity,
                item.RevenueMinor))])));
    }

    // ==========================================
    // Thành viên / người tham dự
    // ==========================================

    /// <summary>
    /// Danh sách người tham dự = vé đã phát hành của sự kiện. Một dòng là MỘT vé, không phải
    /// một người: người mua 4 vé xuất hiện 4 lần, khớp với khái niệm vé mà cổng soát dùng.
    ///
    /// <para><b><c>q</c> chỉ tìm theo mã vé đầy đủ hoặc ghế</b> — hai trường Ticketing sở hữu, nên
    /// phân trang và <c>totalCount</c> vẫn đúng. Không lọc theo email: email người mua nằm ở
    /// Booking, lọc theo nó sẽ bắt buộc phân trang qua hai nguồn và <c>totalCount</c> không còn
    /// khớp với tập hàng trả về.</para>
    /// </summary>
    [EventPermission(EventPermissions.AttendeesRead)]
    [HttpGet("attendees")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.attendees.read")]
    public async Task<ActionResult<ApiResponse<OrganizerAttendeePageDto>>> GetAttendees(
        Guid eventId, int page = 1, int pageSize = 20, Guid? showId = null, string? status = null,
        bool includeEmail = false, string? q = null,
        CancellationToken ct = default)
    {
        if (q?.Length > 100) return BadRequest();
        var scope = await ResolveAsync(eventId, EventPermissions.AttendeesRead, ct);
        if (showId is { } requestedShowId && !scope.ShowIds.Contains(requestedShowId))
            throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");

        if (includeEmail && !await CanReadEmailsAsync(scope, ct))
            throw new ForbiddenException(BusinessErrorCodes.Forbidden,
                "Full buyer emails require catalog.events.attendees.email.read.");

        await auditLog.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), scope.UserId, "catalog.attendees.read", "event_attendees", eventId.ToString("D"),
            AuditLog.Metadata(("organizationId", scope.OrganizationId), ("showId", showId),
                ("page", page), ("pageSize", pageSize), ("includeEmail", includeEmail)),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers["User-Agent"].ToString(), DateTime.UtcNow), ct);

        var ticketPage = await tickets.ListAsync(
            scope.ShowIds, showId, ParseTicketStatus(status), page, pageSize, ct, q);

        // Metadata để dựng tiêu đề + bộ lọc suất diễn đi kèm. Không để client phải gọi
        // /overview (cần quyền báo cáo) chỉ để biết tên sự kiện và có những suất nào.
        var shows = scope.Event.Shows
            .OrderBy(s => s.StartAt)
            .Select(s => new OrganizerShowRefDto(s.Id, s.StartAt, s.EndAt, s.Status))
            .ToList();

        if (ticketPage.Items.Count == 0)
        {
            // Trang rỗng KHÔNG đồng nghĩa tổng bằng 0: người dùng có thể đang ở trang vượt quá
            // trang cuối. Giữ nguyên metadata phân trang để UI vẫn biết còn vé và vẫn hiện
            // phân trang để quay lại — gọi PagedResult.Empty ở đây sẽ báo rằng sự kiện chưa
            // có vé nào, một lời nói dối.
            return Ok(ApiResponse<OrganizerAttendeePageDto>.Ok(new OrganizerAttendeePageDto(
                Header(scope.Event),
                shows,
                new PagedResult<OrganizerAttendeeDto>(
                    Array.Empty<OrganizerAttendeeDto>(),
                    ticketPage.TotalCount,
                    ticketPage.PageNumber,
                    ticketPage.PageSize))));
        }

        // Vé giữ OrderItemId; chỉ Booking mới dịch được id đó thành đơn + email người mua.
        var buyers = await orders.GetBuyersByOrderItemIdsAsync(
            [.. ticketPage.Items.Select(t => t.OrderItemId)], includeBuyerEmail: true, ct);
        // Check-in là trạng thái do Admission giữ, không phải của Ticketing (D11).
        var accepted = await checkIns.GetAcceptedTicketIdsAsync([.. ticketPage.Items.Select(t => t.TicketId)], ct);

        return Ok(ApiResponse<OrganizerAttendeePageDto>.Ok(new OrganizerAttendeePageDto(
            Header(scope.Event),
            shows,
            new PagedResult<OrganizerAttendeeDto>(
                [.. ticketPage.Items.Select(ticket =>
                {
                    var buyer = buyers.GetValueOrDefault(ticket.OrderItemId);
                    return new OrganizerAttendeeDto(
                        ticket.TicketId,
                        ticket.ShowId,
                        buyer?.OrderId,
                        ticket.SeatLabel,
                        ticket.Status,
                        ticket.RevokeReason,
                        ticket.CreatedAt,
                        accepted.Contains(ticket.TicketId),
                        includeEmail ? buyer?.BuyerEmail : MaskEmail(buyer?.BuyerEmail));
                })],
                ticketPage.TotalCount,
                ticketPage.PageNumber,
                ticketPage.PageSize))));
    }

    // ==========================================
    // Báo cáo
    // ==========================================

    /// <summary>
    /// Báo cáo doanh thu/hiệu quả: summary + breakdown theo suất diễn + bảng đơn hàng phân trang.
    /// Dùng CHUNG nguồn số liệu với <c>/overview</c> nên hai màn hình không thể mâu thuẫn nhau.
    /// </summary>
    [EventPermission(EventPermissions.FinanceRead)]
    [HttpGet("reports/revenue")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<ActionResult<ApiResponse<OrganizerRevenueReportDto>>> GetRevenueReport(
        Guid eventId, DateTime? from = null, DateTime? to = null, string? q = null,
        int page = 1, int pageSize = 20, string? tz = null, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, EventPermissions.FinanceRead, ct);
        var window = ResolveWindow(from, to, tz, scope.Event);
        var showIds = scope.ShowIds;

        // `q` lọc theo email người mua. Response không trả email, nhưng đứng ngoài quyền báo
        // cáo rồi dò email vẫn xác nhận được "email này có đơn ở sự kiện của tôi không" — đủ
        // để lộ PII và đủ để dò đơn của người khác. Nên tìm kiếm là quyền riêng: phải có
        // catalog.events.attendees.email.read mới cho dùng.
        if (!string.IsNullOrWhiteSpace(q))
        {
            var allowed = await CanReadEmailsAsync(scope, ct);
            if (!allowed)
            {
                throw new ForbiddenException(
                    BusinessErrorCodes.Forbidden,
                    "Tìm theo email người mua cần quyền catalog.events.attendees.email.read.");
            }
        }

        var ticketTotals = await tickets.GetTotalsAsync(showIds, ct);
        var orderTotals = await orders.GetTotalsAsync(showIds, window.From, window.ToExclusive, scope.Event.Currency, ct);
        var checkInTotals = await checkIns.GetTotalsAsync(showIds, ct);
        var money = await ReadMoneyAsync(showIds, window, ct);
        var orderPage = await orders.ListAsync(
            showIds, window.From, window.ToExclusive, q, page, pageSize, includeBuyerEmail: false, ct);
        var providerFeesByOrder = await refunds.GetProviderFeesByOrderAsync(
            [.. orderPage.Items.Select(order => order.OrderId)], ct);

        return Ok(ApiResponse<OrganizerRevenueReportDto>.Ok(new OrganizerRevenueReportDto(
            Header(scope.Event),
            window,
            orderTotals.Currency,
            new OrganizerRevenueSummaryDto(
                orderTotals.PaidOrderCount,
                ticketTotals.IssuedCount,
                ticketTotals.RevokedCount,
                checkInTotals.CheckedInCount,
                money.Gross,
                money.Refunded,
                money.Gross - money.Refunded,
                money.PlatformFee,
                money.PlatformFeeRefunded,
                money.ProviderFee,
                money.ProviderFeeStatus,
                money.OrganizerPayable,
                money.PayoutStatus),
            BuildShowBreakdown(scope.Event.Shows, ticketTotals, orderTotals, checkInTotals, money),
            new PagedResult<OrganizerOrderDto>(
                [.. orderPage.Items.Select(o => new OrganizerOrderDto(
                    o.OrderId,
                    o.ShowId,
                    o.Status.ToString(),
                    o.AmountMinor,
                    o.Currency,
                    o.TicketQuantity,
                    o.CreatedAt,
                    o.PaidAt,
                    money.RefundedByOrder.GetValueOrDefault(o.OrderId),
                    o.TicketSubtotalMinor,
                    o.PlatformFeeMinor,
                    o.PlatformFeeRefundedMinor,
                    o.VatOnFeeMinor,
                    o.BuyerTotalMinor,
                    providerFeesByOrder.GetValueOrDefault(o.OrderId)?.AmountMinor,
                    providerFeesByOrder.GetValueOrDefault(o.OrderId)?.Status ?? "Unknown",
                    o.OrganizerPayableMinor,
                    o.PayoutStatus?.ToString()))],
                orderPage.TotalCount,
                orderPage.PageNumber,
                orderPage.PageSize))));
    }

    // ==========================================
    // Scope + tiền
    // ==========================================

    private sealed record Scope(EventDto Event, Guid[] ShowIds, Guid UserId, Guid OrganizationId);

    /// <summary>Số liệu từng sự kiện và tổng theo tiền tệ, ghép từ Ticketing, Booking, Payment, Admission.</summary>
    private sealed record EventMetrics(
        OrganizerTicketQueries.Totals Tickets,
        OrganizerCheckInQueries.Totals CheckIns,
        Dictionary<string, OrganizerOrderQueries.Totals> CurrencyTotals,
        Dictionary<string, long> RefundedByCurrency,
        List<OrganizerPortfolioEventDto> Events);

    private async Task<EventMetrics> ComputeEventMetricsAsync(IReadOnlyList<EventDto> events, CancellationToken ct)
    {
        var allShowIds = events.SelectMany(e => e.Shows).Select(s => s.Id).Distinct().ToArray();
        var ticketTotals = await tickets.GetTotalsAsync(allShowIds, ct);
        var checkInTotals = await checkIns.GetTotalsAsync(allShowIds, ct);
        var ticketByShow = ticketTotals.ByShow.ToDictionary(x => x.ShowId);
        var checkInByShow = checkInTotals.ByShow.ToDictionary(x => x.ShowId);

        var paidByShow = new Dictionary<Guid, OrganizerOrderQueries.ShowTotal>();
        var currencyTotals = new Dictionary<string, OrganizerOrderQueries.Totals>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in events.GroupBy(e => e.Currency, StringComparer.OrdinalIgnoreCase))
        {
            var showIds = group.SelectMany(e => e.Shows).Select(s => s.Id).Distinct().ToArray();
            var totals = await orders.GetTotalsAsync(showIds, null, null, group.Key, ct);
            currencyTotals[group.Key] = totals;
            foreach (var showTotal in totals.ByShow) paidByShow[showTotal.ShowId] = showTotal;
        }

        // Payment does not own show IDs. Booking supplies the scoped order→show mapping so
        // confirmed refunds can be assigned to the correct event and currency.
        var paidOrders = await orders.ListPaidOrdersAsync(allShowIds, null, null, ct);
        var refundsByOrder = await refunds.GetRefundedAmountMinorByOrderAsync(
            [.. paidOrders.Select(order => order.OrderId)], ct);
        var refundedByShow = new Dictionary<Guid, long>();
        var refundedByCurrency = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var order in paidOrders)
        {
            var amount = refundsByOrder.GetValueOrDefault(order.OrderId);
            if (amount == 0) continue;
            refundedByShow[order.ShowId] = refundedByShow.GetValueOrDefault(order.ShowId) + amount;
            refundedByCurrency[order.Currency] = refundedByCurrency.GetValueOrDefault(order.Currency) + amount;
        }

        var portfolioEvents = events.Select(e =>
        {
            var showIds = e.Shows.Select(s => s.Id).ToArray();
            return new OrganizerPortfolioEventDto(
                e.Id,
                e.Title,
                e.Status,
                e.Currency,
                e.StartAt,
                e.EndAt,
                showIds.Length,
                showIds.Sum(id => ticketByShow.GetValueOrDefault(id)?.IssuedCount ?? 0),
                showIds.Sum(id => ticketByShow.GetValueOrDefault(id)?.RevokedCount ?? 0),
                showIds.Sum(id => checkInByShow.GetValueOrDefault(id)?.CheckedInCount ?? 0),
                showIds.Sum(id => paidByShow.GetValueOrDefault(id)?.PaidOrderCount ?? 0),
                showIds.Sum(id => paidByShow.GetValueOrDefault(id)?.GrossAmountMinor ?? 0),
                showIds.Sum(id => refundedByShow.GetValueOrDefault(id)))
            {
                TimeZone = e.TimeZone,
                // Sức chứa = tổng capacity hạng vé của các suất chưa hủy; suất hủy không bán được.
                Capacity = e.Shows.Where(show => show.Status != ShowStatus.Cancelled)
                    .Sum(show => show.TicketTypes.Sum(type => type.Capacity))
            };
        }).ToList();

        return new EventMetrics(ticketTotals, checkInTotals, currencyTotals, refundedByCurrency, portfolioEvents);
    }

    private async Task<List<EventDto>> LoadOwnedEventsAsync(Guid userId, Guid organizationId, string permission, CancellationToken ct)
        => await FilterAsync(await LoadVisibleEventsAsync(userId, organizationId, ct), userId, organizationId, permission, ct);

    /// <summary>Flag bật: chỉ giữ sự kiện người gọi có quyền <paramref name="permission"/>.</summary>
    private async Task<List<EventDto>> FilterAsync(
        List<EventDto> events, Guid userId, Guid organizationId, string permission, CancellationToken ct)
    {
        if (eventScope is null) return events;
        var allowed = await eventScope.AccessibleEventIdsAsync(userId, organizationId, permission, ct);
        return allowed is null ? events : events.Where(e => allowed.Contains(e.Id)).ToList();
    }

    private async Task<List<EventDto>> LoadVisibleEventsAsync(Guid userId, Guid organizationId, CancellationToken ct)
    {
        var events = new List<EventDto>();
        var page = 1;
        while (true)
        {
            var result = await eventQueries.SearchMyEventsAsync(new OrganizerEventFilter
            {
                Status = OrganizerEventStatus.All,
                Sort = "start_desc",
                Page = page,
                PageSize = OrganizerEventQueries.MaxPageSize
            }, userId, organizationId, ct);
            events.AddRange(result.Items);
            if (!result.HasNext) return events;
            page++;
        }
    }

    /// <summary>
    /// Tiền trong khoảng. Gross là tổng đơn <c>Paid</c> (Booking); Refunded là tổng attempt ở
    /// trạng thái <c>Refunded</c> (Payment) — tức đã xác minh tiền về từ provider, không phải
    /// "được yêu cầu hoàn".
    ///
    /// <para>Booking là module duy nhất biết order nào thuộc show nào (qua hold); Payment không
    /// biết show. Nên Payment nhận đúng tập orderId đã giới hạn theo sự kiện rồi trả về số tiền
    /// đã hoàn; ánh xạ orderId → showId giữ lại ở đây để breakdown theo suất diễn.</para>
    /// </summary>
    private sealed record Money(
        long Gross,
        long Refunded,
        long PlatformFee,
        long PlatformFeeRefunded,
        long? ProviderFee,
        string ProviderFeeStatus,
        long? OrganizerPayable,
        string? PayoutStatus,
        IReadOnlyDictionary<Guid, long> RefundedByOrder,
        IReadOnlyDictionary<Guid, Guid> ShowByOrder);

    private async Task<Money> ReadMoneyAsync(Guid[] showIds, OrganizerWindowDto window, CancellationToken ct)
    {
        if (showIds.Length == 0) return new Money(0, 0, 0, 0, null, "Unknown", null, null,
            new Dictionary<Guid, long>(), new Dictionary<Guid, Guid>());

        var paid = await orders.ListPaidOrdersAsync(showIds, window.From, window.ToExclusive, ct);
        var refundedByOrder = await refunds.GetRefundedAmountMinorByOrderAsync(
            [.. paid.Select(p => p.OrderId)], ct);
        var providerFees = await refunds.GetProviderFeesByOrderAsync([.. paid.Select(p => p.OrderId)], ct);
        var providerFeeRows = paid.Select(order => providerFees.GetValueOrDefault(order.OrderId)).ToArray();
        var providerComplete = providerFeeRows.Length > 0 && providerFeeRows.All(fee => fee?.AmountMinor is not null);
        var providerStatus = providerComplete
            ? providerFeeRows.Any(fee => fee!.Status == "Reported") ? "Reported" : "Reconciled"
            : "Unknown";
        var payableComplete = paid.Count > 0 && paid.All(order => order.OrganizerPayableMinor is not null);
        var payoutStatus = paid.Count == 0 ? null
            : paid.All(order => order.PayoutStatus == global::Ticketing.Booking.Domain.PayoutStatus.PayoutConfirmed
                && !string.IsNullOrWhiteSpace(order.PayoutReference)
                && order.PayoutConfirmedBy is not null)
                ? "PayoutConfirmed"
                : paid.Any(order => order.PayoutStatus is null)
                    ? "Unknown"
                    : paid.Select(order => order.PayoutStatus).Distinct().Count() == 1
                        ? paid[0].PayoutStatus?.ToString()
                        : "Mixed";
        return new Money(
            paid.Sum(p => p.AmountMinor),
            refundedByOrder.Values.Sum(),
            paid.Sum(p => p.PlatformFeeMinor),
            paid.Sum(p => p.PlatformFeeRefundedMinor),
            providerComplete ? providerFeeRows.Sum(fee => fee!.AmountMinor!.Value) : null,
            providerStatus,
            payableComplete ? paid.Sum(p => p.OrganizerPayableMinor!.Value) : null,
            payoutStatus,
            refundedByOrder,
            paid.ToDictionary(p => p.OrderId, p => p.ShowId));
    }

    /// <summary>
    /// Chốt sở hữu trước khi đọc bất kỳ dữ liệu bán hàng nào. <c>GetMyEventAsync</c> đối chiếu cả
    /// <c>OrganizerId</c> lẫn <c>OrganizationId</c> và ném 404 (không phải 403) để không rò ra sự
    /// tồn tại của sự kiện của tổ chức khác.
    /// </summary>
    private async Task<bool> CanReadEmailsAsync(Scope scope, CancellationToken ct) =>
        await permissions.HasPermissionAsync(scope.UserId, AttendeeEmailReadPermission, scope.OrganizationId, ct)
        || (eventScope?.MembershipEnabled == true
            && await eventScope.CanAsync(scope.Event.Id, scope.UserId, EventPermissions.AttendeesEmailRead, ct));

    private async Task<Scope> ResolveAsync(Guid eventId, string permission, CancellationToken ct)
    {
        var userId = currentUser.UserId
            ?? throw new UnauthorizedException(BusinessErrorCodes.Unauthorized, "Authenticated user id is required.");
        var organizationId = OrganizationContext.TryRead(HttpContext)
            ?? throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        if (eventScope?.MembershipEnabled == true)
            await eventScope.AuthorizeAsync(eventId, userId, organizationId, permission, ct);
        var eventDto = await eventQueries.GetMyEventAsync(eventId, userId, organizationId, ct);
        return new Scope(eventDto, [.. eventDto.Shows.Select(s => s.Id)], userId, organizationId);
    }

    /// <summary>
    /// Chuẩn hoá khoảng ngày thành <c>[from, toExclusive)</c> UTC. <c>to</c> mang nghĩa "tới hết
    /// ngày" nên mốc kết thúc là 00:00 của ngày kế tiếp — cùng quy ước với
    /// <c>GET /api/catalog/events</c>.
    /// </summary>
    private static OrganizerWindowDto ResolveWindow(DateTime? from, DateTime? to) => OrganizerReportWindow.Resolve(from, to);

    /// <summary>
    /// Khoảng ngày của báo cáo theo lịch của <paramref name="tz"/>; bỏ trống = múi giờ sự kiện,
    /// "UTC" = ngày UTC như trước (client cũ). Cùng quy ước với <c>reports/timeseries</c>.
    /// </summary>
    private static OrganizerWindowDto ResolveWindow(DateTime? from, DateTime? to, string? tz, EventDto e)
    {
        var timeZoneId = string.IsNullOrWhiteSpace(tz) ? e.TimeZone : tz.Trim();
        if (!global::Ticketing.Catalog.Domain.EventTimeZone.IsValid(timeZoneId))
            throw new BadHttpRequestException("tz must be an IANA time zone.");
        return timeZoneId == "UTC" ? ResolveWindow(from, to) : OrganizerReportWindow.ResolveLocalDays(from, to, timeZoneId);
    }

    private static OrganizerEventHeaderDto Header(EventDto e) => new(
        e.Id, e.Title, e.Status, e.Currency, e.StartAt, e.EndAt, e.Shows.Count, e.TimeZone);

    private static TicketStatus? ParseTicketStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "issued" => TicketStatus.Issued,
        "revoked" => TicketStatus.Revoked,
        _ => null,
    };

    private static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        return at <= 0 || at == email.Length - 1 ? "***" : $"{email[0]}***{email[at..]}";
    }

    private static string ResolveTicketTypeName(IReadOnlyList<ShowDto> shows, Guid showId, Guid ticketTypeId) =>
        shows.FirstOrDefault(s => s.Id == showId)?.TicketTypes.FirstOrDefault(t => t.Id == ticketTypeId)?.Name
        ?? "Hạng vé";

    private static List<OrganizerShowTotalDto> BuildShowBreakdown(
        IReadOnlyList<ShowDto> shows,
        OrganizerTicketQueries.Totals ticketTotals,
        OrganizerOrderQueries.Totals orderTotals,
        OrganizerCheckInQueries.Totals checkInTotals,
        Money money)
    {
        var result = new List<OrganizerShowTotalDto>(shows.Count);
        foreach (var show in shows.OrderBy(s => s.StartAt))
        {
            var ticket = ticketTotals.ByShow.FirstOrDefault(t => t.ShowId == show.Id);
            var order = orderTotals.ByShow.FirstOrDefault(o => o.ShowId == show.Id);
            var checkIn = checkInTotals.ByShow.FirstOrDefault(c => c.ShowId == show.Id);
            result.Add(new OrganizerShowTotalDto(
                show.Id,
                show.StartAt,
                show.EndAt,
                show.Status,
                ticket?.IssuedCount ?? 0,
                ticket?.RevokedCount ?? 0,
                checkIn?.CheckedInCount ?? 0,
                checkIn?.FirstCheckedInAt,
                checkIn?.LastCheckedInAt,
                order?.PaidOrderCount ?? 0,
                order?.GrossAmountMinor ?? 0,
                RefundedForShow(money, show.Id)));
        }
        return result;
    }

    private static long RefundedForShow(Money money, Guid showId)
        => money.RefundedByOrder
            .Where(pair => money.ShowByOrder.TryGetValue(pair.Key, out var owner) && owner == showId)
            .Sum(pair => pair.Value);
}
