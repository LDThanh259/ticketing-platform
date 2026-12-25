using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment.Application;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Api.Controllers;

public sealed record ConfirmManualPaymentRequest(string Method, string Reference, long AmountMinor, string Currency, string Reason);
public sealed record IssueOrderTicketsRequest(string Reason);

[ApiController]
[Authorize]
[Route("api/admin/orders")]
[Route("api/catalog/events/mine/{eventId:guid}/orders")]
public sealed class OrderOperationsController(
    BookingDbContext booking, PaymentDbContext payment, TicketingDbContext ticketing,
    CatalogDbContext catalog, ICurrentUserContext user, IAuthorizationDecisionService permissions,
    IServiceScopeFactory scopeFactory, IAuditLogWriter audit, EventScope? eventScope = null) : ControllerBase
{
    private bool MembershipEnabled => eventScope?.MembershipEnabled == true;

    [HttpGet]
    public async Task<IActionResult> List(Guid? eventId, string? q, string? status,
        int page = 1, int pageSize = 25, string? include = null, CancellationToken ct = default)
    {
        if (!await AllowedAsync(eventId, "financial.payments.review.global", "catalog.events.reports.read", ct, EventPermissions.OrdersRead)) return Forbid();
        var query = booking.Orders.AsNoTracking().Where(o => o.Hold != null);
        if (eventId is Guid id)
        {
            var shows = await ShowIdsAsync(id, EventPermissions.OrdersRead, ct);
            query = query.Where(o => shows.Contains(o.Hold!.ShowId));
        }
        return await ListRowsAsync(query, q, status, page, pageSize, IncludesFacets(include), ct);
    }

    /// <summary>
    /// Đơn của mọi sự kiện thuộc organizer + tổ chức hiện tại. Bộ lọc: <c>eventId</c>, <c>showId</c>
    /// (chỉ trong phạm vi của mình; ngoài phạm vi = danh sách rỗng, không lộ là có tồn tại),
    /// <c>from</c>/<c>to</c> theo thời điểm tạo đơn, nửa mở [from, to) và là UTC,
    /// <c>paymentMethod</c> theo lần thanh toán gần nhất (xem <see cref="PaymentMethods"/>).
    /// </summary>
    [EventPermission(EventPermissions.OrdersRead, "")]
    [HttpGet("~/api/catalog/events/mine/orders")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<IActionResult> ListOrganizerOrders(string? q, string? status,
        Guid? eventId = null, Guid? showId = null, DateTime? from = null, DateTime? to = null,
        string? paymentMethod = null, int page = 1, int pageSize = 25, string? include = null, CancellationToken ct = default)
    {
        var scoped = await OrganizerOrdersAsync(eventId, showId, from, to, ct, paymentMethod);
        if (scoped.Error is not null) return scoped.Error;
        return await ListRowsAsync(scoped.Query!, q, status, page, pageSize, IncludesFacets(include), ct);
    }

    /// <summary>
    /// CSV của đúng bộ lọc màn danh sách (không phân trang), tối đa <see cref="MaxExportRows"/> dòng.
    /// Không có email/điện thoại người mua: xuất file là đưa dữ liệu ra khỏi hệ thống, nên chỉ chứa
    /// số liệu đơn. Mỗi lần xuất ghi audit.
    /// </summary>
    [EventPermission(EventPermissions.OrdersRead, "")]
    [HttpGet("~/api/catalog/events/mine/orders/export")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<IActionResult> ExportOrganizerOrders(string? q, string? status,
        Guid? eventId = null, Guid? showId = null, DateTime? from = null, DateTime? to = null,
        string? paymentMethod = null, CancellationToken ct = default)
    {
        if (q?.Length > 100) return BadRequest();
        var scoped = await OrganizerOrdersAsync(eventId, showId, from, to, ct, paymentMethod);
        if (scoped.Error is not null) return scoped.Error;
        var now = DateTime.UtcNow;
        var query = OrderListQuery.ApplySearch(scoped.Query!, q);
        if (!OrderListQuery.TryApplyStatus(query, status, now, out query)) return BadRequest();

        var total = await query.CountAsync(ct);
        if (total > MaxExportRows)
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Too many orders to export.",
                detail: $"{total} orders match; narrow the filters to at most {MaxExportRows}.");

        var rows = await query.OrderByDescending(o => o.CreatedAt).ThenBy(o => o.Id)
            .Select(o => new { o.Id, o.CreatedAt, o.PaidAt, o.EventName, o.ShowStartAt, o.Status, o.ExpiresAt,
                quantity = o.Items.Sum(i => i.Quantity), o.TicketSubtotalMinor, o.PlatformFeeMinor,
                o.BuyerTotalMinor, o.OrganizerPayableMinor, o.Currency })
            .ToListAsync(ct);
        var ids = rows.Select(o => o.Id).ToArray();
        var providers = (await payment.PaymentAttempts.AsNoTracking().Where(p => ids.Contains(p.OrderId))
                .OrderByDescending(p => p.CreatedAt).Select(p => new { p.OrderId, p.Provider }).ToListAsync(ct))
            .GroupBy(p => p.OrderId).ToDictionary(g => g.Key, g => g.First().Provider);

        await audit.WriteAsync(new(Guid.NewGuid(), user.UserId, "order.export", "organization",
            OrganizationContext.TryRead(HttpContext)?.ToString(),
            AuditMetadata.From(("rows", rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("eventId", eventId?.ToString() ?? ""), ("status", status ?? ""), ("paymentMethod", paymentMethod ?? "")),
            HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString(), DateTimeOffset.UtcNow), ct);

        var csv = new System.Text.StringBuilder();
        // RFC 4180: mọi dòng kết thúc bằng CRLF. Không dùng AppendLine vì nó theo hệ điều hành (LF trên Linux).
        csv.Append("order_id,created_at_utc,paid_at_utc,event,show_start_utc,status,tickets,ticket_subtotal_minor,platform_fee_minor,buyer_total_minor,organizer_payable_minor,currency,payment_provider").Append("\r\n");
        foreach (var o in rows)
        {
            csv.AppendJoin(',',
                o.Id.ToString("D"), Iso(o.CreatedAt), Iso(o.PaidAt), CsvField(o.EventName), Iso(o.ShowStartAt),
                OrderStatusRules.EffectiveStatus(o.Status, o.ExpiresAt, now).ToString(),
                o.quantity.ToString(System.Globalization.CultureInfo.InvariantCulture),
                o.TicketSubtotalMinor.ToString(System.Globalization.CultureInfo.InvariantCulture),
                o.PlatformFeeMinor.ToString(System.Globalization.CultureInfo.InvariantCulture),
                o.BuyerTotalMinor.ToString(System.Globalization.CultureInfo.InvariantCulture),
                o.OrganizerPayableMinor?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                o.Currency, CsvField(providers.GetValueOrDefault(o.Id)));
            csv.Append("\r\n");
        }
        // BOM để Excel đọc đúng tiếng Việt.
        var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"orders-{now:yyyyMMdd-HHmm}.csv");
    }

    /// <summary>
    /// Chi tiết một đơn trong phạm vi của mình: dòng vé, vé đã phát hành, các lần thanh toán và mốc
    /// thời gian. Email người mua bị che trừ khi có quyền <c>catalog.events.attendees.email.read</c>.
    /// Đơn ngoài phạm vi trả 404 như đơn không tồn tại.
    /// </summary>
    [EventPermission(EventPermissions.OrdersRead, "")]
    [HttpGet("~/api/catalog/events/mine/orders/{orderId:guid}")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<IActionResult> GetOrganizerOrder(Guid orderId, CancellationToken ct = default)
    {
        var scoped = await OrganizerOrdersAsync(null, null, null, null, ct);
        if (scoped.Error is not null) return scoped.Error;
        var order = await scoped.Query!.Where(o => o.Id == orderId)
            .Select(o => new
            {
                o.Id, o.EventId, o.EventName, ShowId = o.Hold!.ShowId, o.ShowStartAt, o.VenueName, o.Status, o.ExpiresAt,
                o.CreatedAt, o.PaidAt, o.Currency, o.TicketSubtotalMinor, o.PlatformFeeMinor, o.PlatformFeeRefundedMinor,
                o.BuyerTotalMinor, o.OrganizerPayableMinor, o.PayoutStatus, o.BuyerFullName, o.BuyerEmail,
                Items = o.Items.Select(i => new { i.Id, i.TicketTypeId, i.TicketTypeName, i.UnitPriceMinor, i.Quantity }).ToList()
            })
            .SingleOrDefaultAsync(ct);
        if (order is null) return NotFound();

        var itemIds = order.Items.Select(i => i.Id).ToArray();
        var tickets = await ticketing.Tickets.AsNoTracking().Where(t => itemIds.Contains(t.OrderItemId))
            .OrderBy(t => t.OrderItemId).ThenBy(t => t.Ordinal)
            .Select(t => new { ticketId = t.Id, orderItemId = t.OrderItemId, t.Ordinal, t.SeatLabel,
                status = t.Status.ToString(), t.CreatedAt, t.RevokedAt })
            .ToListAsync(ct);
        var payments = await payment.PaymentAttempts.AsNoTracking().Where(p => p.OrderId == orderId)
            .OrderBy(p => p.CreatedAt)
            .Select(p => new { p.Provider, status = p.Status.ToString(), p.AmountMinor, p.Currency, p.CreatedAt, p.PaidAt, p.RefundedAt })
            .ToListAsync(ct);

        // Như báo cáo người tham dự: quyền tổ chức, hoặc quyền cấp sự kiện trên sự kiện của đơn.
        // Đơn lịch sử có thể chưa có EventId (migration chỉ điền ShowId): lấy sự kiện qua suất diễn.
        var canReadEmail = user.UserId is Guid actor && OrganizationContext.TryRead(HttpContext) is Guid organizationId
            && (await permissions.HasPermissionAsync(actor, "catalog.events.attendees.email.read", organizationId, ct)
                || (MembershipEnabled
                    && (order.EventId ?? await catalog.Shows.AsNoTracking().Where(s => s.Id == order.ShowId)
                            .Select(s => (Guid?)s.EventId).FirstOrDefaultAsync(ct)) is Guid orderEvent
                    && await eventScope!.CanAsync(orderEvent, actor, EventPermissions.AttendeesEmailRead, ct)));
        var now = DateTime.UtcNow;
        var effective = OrderStatusRules.EffectiveStatus(order.Status, order.ExpiresAt, now);

        var timeline = new List<OrderTimelineEntry> { new("created", order.CreatedAt) };
        foreach (var attempt in payments)
        {
            timeline.Add(new("paymentStarted", attempt.CreatedAt, attempt.Provider));
            if (attempt.PaidAt is DateTime paidAt) timeline.Add(new("paid", paidAt, attempt.Provider));
            if (attempt.RefundedAt is DateTime refundedAt) timeline.Add(new("refunded", refundedAt, attempt.Provider));
        }
        if (payments.Count == 0 && order.PaidAt is DateTime manualPaidAt) timeline.Add(new("paid", manualPaidAt));
        foreach (var ticket in tickets)
            if (ticket.RevokedAt is DateTime revokedAt) timeline.Add(new("ticketRevoked", revokedAt, Ordinal: ticket.Ordinal));
        if (tickets.Count > 0) timeline.Add(new("ticketsIssued", tickets.Min(t => t.CreatedAt), Count: tickets.Count));
        if (effective == OrderStatus.Expired) timeline.Add(new("expired", order.ExpiresAt));

        return Ok(new
        {
            orderId = order.Id, order.EventId, order.EventName, order.ShowId, order.ShowStartAt, order.VenueName,
            status = effective.ToString(), order.ExpiresAt, order.CreatedAt, order.PaidAt, order.Currency,
            order.TicketSubtotalMinor, order.PlatformFeeMinor, order.PlatformFeeRefundedMinor,
            amountMinor = order.BuyerTotalMinor, order.OrganizerPayableMinor, payoutStatus = order.PayoutStatus?.ToString(),
            buyer = new { fullName = order.BuyerFullName, email = canReadEmail ? order.BuyerEmail : MaskEmail(order.BuyerEmail), emailMasked = !canReadEmail },
            items = order.Items.Select(i => new { i.TicketTypeId, i.TicketTypeName, i.UnitPriceMinor, i.Quantity,
                tickets = tickets.Where(t => t.orderItemId == i.Id).Select(t => new { t.ticketId, t.Ordinal, t.SeatLabel, t.status, issuedAt = t.CreatedAt, t.RevokedAt }) }),
            payments,
            timeline = timeline.OrderBy(entry => entry.At)
        });
    }

    private const int MaxExportRows = 10_000;

    /// <summary>Một mốc trong lịch sử đơn; trường không áp dụng để null.</summary>
    private sealed record OrderTimelineEntry(string Type, DateTime At, string? Provider = null, int? Count = null, int? Ordinal = null);

    private sealed record OrganizerScope(IQueryable<Order>? Query, IActionResult? Error);

    /// <summary>
    /// Query đơn đã giới hạn theo organizer + tổ chức hiện tại và bộ lọc phạm vi. Không bao giờ
    /// rơi về danh sách toàn hệ thống khi thiếu tổ chức hay quyền.
    /// </summary>
    /// <summary>
    /// Giá trị hợp lệ của <c>paymentMethod</c>: provider ghi trên lần thanh toán (PayPal online, Cash /
    /// BankTransfer khi xác nhận thủ công) và <c>none</c> cho đơn chưa có lần thanh toán nào.
    /// </summary>
    internal static readonly string[] PaymentMethods = ["PayPal", "Cash", "BankTransfer", "none"];

    private async Task<OrganizerScope> OrganizerOrdersAsync(
        Guid? eventId, Guid? showId, DateTime? from, DateTime? to, CancellationToken ct, string? paymentMethod = null)
    {
        string? method = null;
        if (!string.IsNullOrWhiteSpace(paymentMethod))
        {
            method = PaymentMethods.FirstOrDefault(m => string.Equals(m, paymentMethod.Trim(), StringComparison.OrdinalIgnoreCase));
            if (method is null) return new(null, BadRequest());
        }
        if (user.UserId is not Guid actor || OrganizationContext.TryRead(HttpContext) is not Guid organizationId)
            return new(null, Forbid());
        var orderEvents = MembershipEnabled
            ? (await eventScope!.AccessibleEventIdsAsync(actor, organizationId, EventPermissions.OrdersRead, ct))!.ToArray()
            : null;
        if (orderEvents is null
                ? !await permissions.HasPermissionAsync(actor, "catalog.events.reports.read", organizationId, ct)
                : orderEvents.Length == 0 && !await permissions.HasPermissionAsync(actor, "catalog.events.reports.read", organizationId, ct))
            return new(null, Forbid());
        if (from is not null && to is not null && from >= to) return new(null, BadRequest());

        var shows = orderEvents is null
            ? catalog.Shows.AsNoTracking()
                .Where(show => catalog.Events.Any(e => e.Id == show.EventId && e.OrganizerId == actor && e.OrganizationId == organizationId))
            : catalog.Shows.AsNoTracking()
                .Where(show => orderEvents.Contains(show.EventId)
                    && catalog.Events.Any(e => e.Id == show.EventId && e.OrganizationId == organizationId));
        if (eventId is Guid scopedEvent) shows = shows.Where(show => show.EventId == scopedEvent);
        if (showId is Guid scopedShow) shows = shows.Where(show => show.Id == scopedShow);
        var showIds = await shows.Select(show => show.Id).ToArrayAsync(ct);

        var query = booking.Orders.AsNoTracking().Where(o => o.Hold != null && showIds.Contains(o.Hold.ShowId));
        if (from is DateTime fromUtc)
        {
            var value = DateTime.SpecifyKind(fromUtc.ToUniversalTime(), DateTimeKind.Utc);
            query = query.Where(o => o.CreatedAt >= value);
        }
        if (to is DateTime toUtc)
        {
            var value = DateTime.SpecifyKind(toUtc.ToUniversalTime(), DateTimeKind.Utc);
            query = query.Where(o => o.CreatedAt < value);
        }
        if (method is not null)
        {
            // Đơn và lần thanh toán ở hai context khác nhau nên không join được trong một câu SQL:
            // lấy id đơn trong phạm vi, rồi chọn đơn có lần thanh toán GẦN NHẤT khớp provider,
            // đúng với cột "Thanh toán" của danh sách.
            var scopedIds = await query.Select(o => o.Id).ToArrayAsync(ct);
            var latest = (await payment.PaymentAttempts.AsNoTracking().Where(p => scopedIds.Contains(p.OrderId))
                    .Select(p => new { p.OrderId, p.Provider, p.CreatedAt }).ToListAsync(ct))
                .GroupBy(p => p.OrderId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.CreatedAt).First().Provider);
            var matching = method == "none"
                ? scopedIds.Where(id => !latest.ContainsKey(id)).ToArray()
                : latest.Where(pair => string.Equals(pair.Value, method, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray();
            query = query.Where(o => matching.Contains(o.Id));
        }
        return new(query, null);
    }

    private static string Iso(DateTime? value) => value is DateTime v
        ? DateTime.SpecifyKind(v, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)
        : "";

    /// <summary>Trích dẫn kiểu RFC 4180 và chặn công thức (CSV injection) khi mở bằng bảng tính.</summary>
    private static string CsvField(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        return at <= 0 || at == email.Length - 1 ? "***" : $"{email[0]}***{email[at..]}";
    }

    private static bool IncludesFacets(string? include) =>
        include?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains("facets", StringComparer.OrdinalIgnoreCase) == true;

    private async Task<IActionResult> ListRowsAsync(IQueryable<Order> query, string? q, string? status,
        int page, int pageSize, bool includeFacets, CancellationToken ct)
    {
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100 || q?.Length > 100) return BadRequest();
        var now = DateTime.UtcNow;
        query = OrderListQuery.ApplySearch(query, q);
        if (!OrderListQuery.TryApplyStatus(query, status, now, out var filtered)) return BadRequest();
        // Facet đếm trên query CHƯA lọc status — xem OrderListQuery.CountStatusFacetsAsync.
        var facets = includeFacets ? await OrderListQuery.CountStatusFacetsAsync(query, now, ct) : null;
        query = filtered;
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(o => o.CreatedAt).ThenBy(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(o => new { o.Id, o.EventName, o.ShowStartAt, o.Status, o.ExpiresAt, o.CreatedAt,
                o.PaidAt, o.BuyerTotalMinor, o.Currency, quantity = o.Items.Sum(i => i.Quantity),
                itemIds = o.Items.Select(i => i.Id).ToArray() }).ToListAsync(ct);
        var ids = rows.Select(o => o.Id).ToArray();
        var attempts = await payment.PaymentAttempts.AsNoTracking().Where(p => ids.Contains(p.OrderId))
            .OrderByDescending(p => p.CreatedAt).Select(p => new { p.OrderId, p.Provider, p.Status }).ToListAsync(ct);
        var itemIds = rows.SelectMany(o => o.itemIds).ToArray();
        var issued = await ticketing.Tickets.AsNoTracking().Where(t => itemIds.Contains(t.OrderItemId))
            .GroupBy(t => t.OrderItemId).Select(g => new { itemId = g.Key, count = g.Count() }).ToDictionaryAsync(x => x.itemId, x => x.count, ct);
        return Ok(new { total, page, pageSize, facets, items = rows.Select(o => new
        {
            orderId = o.Id, o.EventName, o.ShowStartAt, status = OrderStatusRules.EffectiveStatus(o.Status, o.ExpiresAt, DateTime.UtcNow).ToString(),
            o.ExpiresAt, o.CreatedAt, o.PaidAt, amountMinor = o.BuyerTotalMinor, o.Currency, ticketQuantity = o.quantity,
            issuedTickets = o.itemIds.Sum(i => issued.GetValueOrDefault(i)),
            paymentProvider = attempts.FirstOrDefault(a => a.OrderId == o.Id)?.Provider,
            paymentStatus = attempts.FirstOrDefault(a => a.OrderId == o.Id)?.Status.ToString(),
            hasPaymentAttempt = attempts.Any(a => a.OrderId == o.Id)
        }) });
    }

    [HttpPost("{orderId:guid}/manual-payment")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Confirm(Guid? eventId, Guid orderId, ConfirmManualPaymentRequest request, CancellationToken ct)
    {
        if (!await AllowedAsync(eventId, "financial.payments.confirm.manual.global", "financial.payments.confirm.manual.org", ct, EventPermissions.PaymentsConfirm)) return Forbid();
        var scope = await ResolveOrderScopeAsync(eventId, orderId, EventPermissions.PaymentsConfirm, ct);
        if (scope is null) return NotFound();
        await using var services = scopeFactory.CreateAsyncScope();
        try
        {
            var result = await services.ServiceProvider.GetRequiredService<PaymentSettlementService>().ConfirmManualPaymentAsync(
                new(orderId, scope.Value.OrganizationId, scope.Value.ShowIds, user.UserId!.Value,
                    request.Method, request.Reference, request.AmountMinor, request.Currency, request.Reason), audit, ct);
            return result.Outcome is "confirmed" or "already_confirmed" ? Ok(result)
                : result.Outcome == "invalid_manual_receipt" ? BadRequest(new { error = result.Outcome })
                : Conflict(new { error = result.Outcome });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { error = "payment_attempt_or_receipt_conflict" });
        }
        catch (InvalidOperationException)
        {
            return Conflict(new { error = "inventory_or_order_changed" });
        }
    }

    [HttpPost("{orderId:guid}/issue-tickets")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Issue(Guid? eventId, Guid orderId, IssueOrderTicketsRequest request, CancellationToken ct)
    {
        if (!await AllowedAsync(eventId, "ticketing.tickets.issue.global", "ticketing.tickets.issue.org", ct, EventPermissions.TicketsReissue)) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500) return BadRequest();
        if (await ResolveOrderScopeAsync(eventId, orderId, EventPermissions.TicketsReissue, ct) is null) return NotFound();
        // Record intent before the side effect; the normal issuer locks and rechecks Paid.
        await audit.WriteAsync(new(Guid.NewGuid(), user.UserId, "ticket.manual_issue.requested", "order", orderId.ToString(),
            AuditMetadata.From(("reason", request.Reason.Trim())), HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers.UserAgent.ToString(), DateTimeOffset.UtcNow), ct);
        await using var services = scopeFactory.CreateAsyncScope();
        try
        {
            return Ok(await services.ServiceProvider.GetRequiredService<ITicketIssuer>().IssueForPaidOrderAsync(orderId, ct));
        }
        catch (OutboxPermanentException) { return Conflict(new { error = "order_not_issuable" }); }
    }

    [HttpPost("{orderId:guid}/reconcile-payment")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Reconcile(Guid? eventId, Guid orderId,
        [FromServices] IPaymentProvider provider, [FromServices] IPaymentSettlementService settlement, CancellationToken ct)
    {
        if (!await AllowedAsync(eventId, "financial.payments.review.global", "financial.payments.review.org", ct, EventPermissions.PaymentsReview)) return Forbid();
        if (await ResolveOrderScopeAsync(eventId, orderId, EventPermissions.PaymentsReview, ct) is null) return NotFound();
        var attempt = await payment.PaymentAttempts.AsNoTracking().Where(p => p.OrderId == orderId)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(ct);
        if (attempt is null || attempt.Provider != provider.ProviderName)
            return Conflict(new { error = "payment_provider_query_unavailable" });
        PaymentProviderQueryResult result;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            result = await provider.QueryPaymentAsync(attempt.ProviderReference, timeout.Token);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TimeoutException or OperationCanceledException) && !ct.IsCancellationRequested)
        {
            return StatusCode(502, new { error = "payment_provider_query_failed" });
        }
        if (result.ProviderReference != attempt.ProviderReference)
            return Conflict(new { error = "provider_reference_mismatch" });
        await audit.WriteAsync(new(Guid.NewGuid(), user.UserId, "payment.order.provider_query", "order", orderId.ToString(),
            AuditMetadata.From(("provider", attempt.Provider), ("providerStatus", result.Status.ToString())),
            HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString(), DateTimeOffset.UtcNow), ct);
        var applied = result.Status == PaymentProviderStatus.Succeeded
            ? await settlement.ApplyVerifiedPaymentSuccessAsync(new(attempt.Id, result.ProviderReference, null,
                result.TransactionReference, result.AmountMinor, result.Currency, "operator_order_review"), ct) : null;
        return Ok(new { providerStatus = result.Status.ToString(), outcome = applied?.Outcome.ToString() ?? "StillRequiresReview" });
    }

    private async Task<bool> AllowedAsync(Guid? eventId, string global, string organization, CancellationToken ct, string eventPermission)
    {
        if (user.UserId is not Guid actor) return false;
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (eventId is not null && organizationId is null) return false;
        if (await permissions.HasPermissionAsync(actor, eventId is null ? global : organization,
                eventId is null ? null : organizationId, ct))
            return true;
        // Nhân sự sự kiện: quyền cấp sự kiện thay cho quyền tổ chức, chỉ trên route của sự kiện.
        return MembershipEnabled && eventId is Guid id
            && await catalog.Events.AnyAsync(e => e.Id == id && e.OrganizationId == organizationId, ct)
            && await eventScope!.CanAsync(id, actor, eventPermission, ct);
    }

    /// <summary>
    /// Suất diễn của sự kiện trên route, khi người gọi có <paramref name="eventPermission"/> trên
    /// chính sự kiện đó. Qua được kiểm quyền tổ chức chưa đủ: vai trò "organizer" chỉ có quyền trên
    /// sự kiện mình tạo, còn trên sự kiện được giao làm quản lý thì chỉ có quyền của vai trò đó.
    /// </summary>
    private async Task<Guid[]> ShowIdsAsync(Guid eventId, string eventPermission, CancellationToken ct)
    {
        var organization = OrganizationContext.TryRead(HttpContext);
        var owns = MembershipEnabled
            ? user.UserId is Guid actor
                && await catalog.Events.AnyAsync(e => e.Id == eventId && e.OrganizationId == organization, ct)
                && await eventScope!.CanAsync(eventId, actor, eventPermission, ct)
            : await catalog.Events.AnyAsync(e => e.Id == eventId && e.OrganizerId == user.UserId && e.OrganizationId == organization, ct);
        return owns ? await catalog.Shows.Where(s => s.EventId == eventId).Select(s => s.Id).ToArrayAsync(ct) : [];
    }

    private async Task<(Guid OrganizationId, Guid[] ShowIds)?> ResolveOrderScopeAsync(
        Guid? eventId, Guid orderId, string eventPermission, CancellationToken ct)
    {
        var show = await booking.Orders.Where(o => o.Id == orderId && o.Hold != null)
            .Select(o => (Guid?)o.Hold!.ShowId).SingleOrDefaultAsync(ct);
        if (show is null) return null;
        if (eventId is Guid id && !(await ShowIdsAsync(id, eventPermission, ct)).Contains(show.Value)) return null;
        var organization = await (from s in catalog.Shows join e in catalog.Events on s.EventId equals e.Id
            where s.Id == show select (Guid?)e.OrganizationId).SingleOrDefaultAsync(ct);
        return organization is Guid org ? (org, [show.Value]) : null;
    }
}
