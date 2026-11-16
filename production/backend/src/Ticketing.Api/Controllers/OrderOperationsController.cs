using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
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
    IServiceScopeFactory scopeFactory, IAuditLogWriter audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid? eventId, string? q, string? status,
        int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (!await AllowedAsync(eventId, "financial.payments.review.global", "catalog.events.reports.read", ct)) return Forbid();
        var query = booking.Orders.AsNoTracking().Where(o => o.Hold != null);
        if (eventId is Guid id)
        {
            var shows = await ShowIdsAsync(id, ct);
            query = query.Where(o => shows.Contains(o.Hold!.ShowId));
        }
        return await ListRowsAsync(query, q, status, page, pageSize, ct);
    }

    [HttpGet("~/api/catalog/events/mine/orders")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.reports.read")]
    public async Task<IActionResult> ListOrganizerOrders(string? q, string? status,
        int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (user.UserId is not Guid actor || OrganizationContext.TryRead(HttpContext) is not Guid organizationId)
            return Forbid();

        var allowed = await permissions.HasPermissionAsync(actor, "catalog.events.reports.read", organizationId, ct);
        if (!allowed) return Forbid();

        // The all-events view is still owner- and organization-scoped. Never fall back to
        // the admin-wide list when organization context or ownership is missing.
        var showIds = await catalog.Shows.AsNoTracking()
            .Where(show => catalog.Events.Any(e => e.Id == show.EventId && e.OrganizerId == actor && e.OrganizationId == organizationId))
            .Select(show => show.Id)
            .ToArrayAsync(ct);
        var query = booking.Orders.AsNoTracking().Where(o => o.Hold != null && showIds.Contains(o.Hold.ShowId));
        return await ListRowsAsync(query, q, status, page, pageSize, ct);
    }

    private async Task<IActionResult> ListRowsAsync(IQueryable<Order> query, string? q, string? status,
        int page, int pageSize, CancellationToken ct)
    {
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100 || q?.Length > 100) return BadRequest();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status, out var parsed) || !Enum.IsDefined(parsed)) return BadRequest();
            query = parsed == OrderStatus.Expired
                ? query.Where(o => o.Status == parsed || (o.Status == OrderStatus.PendingPayment && o.ExpiresAt <= DateTime.UtcNow))
                : parsed == OrderStatus.PendingPayment
                    ? query.Where(o => o.Status == parsed && o.ExpiresAt > DateTime.UtcNow)
                    : query.Where(o => o.Status == parsed);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            if (Guid.TryParse(q.Trim(), out var orderId)) query = query.Where(o => o.Id == orderId);
            else query = query.Where(o => o.EventName != null && o.EventName.Contains(q.Trim()));
        }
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
        return Ok(new { total, page, pageSize, items = rows.Select(o => new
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
        if (!await AllowedAsync(eventId, "financial.payments.confirm.manual.global", "financial.payments.confirm.manual.org", ct)) return Forbid();
        var scope = await ResolveOrderScopeAsync(eventId, orderId, ct);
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
        if (!await AllowedAsync(eventId, "ticketing.tickets.issue.global", "ticketing.tickets.issue.org", ct)) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500) return BadRequest();
        if (await ResolveOrderScopeAsync(eventId, orderId, ct) is null) return NotFound();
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
        if (!await AllowedAsync(eventId, "financial.payments.review.global", "financial.payments.review.org", ct)) return Forbid();
        if (await ResolveOrderScopeAsync(eventId, orderId, ct) is null) return NotFound();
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

    private Task<bool> AllowedAsync(Guid? eventId, string global, string organization, CancellationToken ct) =>
        user.UserId is Guid actor && (eventId is null || OrganizationContext.TryRead(HttpContext) is not null)
            ? permissions.HasPermissionAsync(actor, eventId is null ? global : organization,
            eventId is null ? null : OrganizationContext.TryRead(HttpContext), ct) : Task.FromResult(false);

    private async Task<Guid[]> ShowIdsAsync(Guid eventId, CancellationToken ct)
    {
        var organization = OrganizationContext.TryRead(HttpContext);
        var owns = await catalog.Events.AnyAsync(e => e.Id == eventId && e.OrganizerId == user.UserId && e.OrganizationId == organization, ct);
        return owns ? await catalog.Shows.Where(s => s.EventId == eventId).Select(s => s.Id).ToArrayAsync(ct) : [];
    }

    private async Task<(Guid OrganizationId, Guid[] ShowIds)?> ResolveOrderScopeAsync(Guid? eventId, Guid orderId, CancellationToken ct)
    {
        var show = await booking.Orders.Where(o => o.Id == orderId && o.Hold != null)
            .Select(o => (Guid?)o.Hold!.ShowId).SingleOrDefaultAsync(ct);
        if (show is null) return null;
        if (eventId is Guid id && !(await ShowIdsAsync(id, ct)).Contains(show.Value)) return null;
        var organization = await (from s in catalog.Shows join e in catalog.Events on s.EventId equals e.Id
            where s.Id == show select (Guid?)e.OrganizationId).SingleOrDefaultAsync(ct);
        return organization is Guid org ? (org, [show.Value]) : null;
    }
}
