using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Auth;

namespace Ticketing.Api.Controllers;

public sealed record EventPayoutActionRequest(
    string ExpectedVersion, int ExpectedOrderCount, long ExpectedAmountMinor, string? ReferenceId);

[ApiController]
[Route("api/admin/financial/events")]
[Authorize(Policy = "RequirePermission")]
[RequirePermission("financial.payouts.manage.global")]
public sealed class EventPayoutsController(
    BookingDbContext booking, CatalogDbContext catalog, ICurrentUserContext currentUser,
    IAuditLogService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? q, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100 || q?.Length > 100) return BadRequest();
        var query = catalog.Events.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            if (Guid.TryParse(q.Trim(), out var id)) query = query.Where(e => e.Id == id);
            else query = query.Where(e => e.Title.ToLower().Contains(q.Trim().ToLower()));
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(e => e.StartAt).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new { eventId = e.Id, title = e.Title, currency = e.Currency, startAt = e.StartAt }).ToListAsync(ct);
        return Ok(new { items, total, page, pageSize });
    }

    [HttpGet("{eventId:guid}/payout")]
    public async Task<IActionResult> Get(Guid eventId, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100) return BadRequest();
        var item = await catalog.Events.AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId, ct);
        if (item is null) return NotFound();
        var shows = await ShowIdsAsync(eventId, ct);
        var orders = await ReadOrdersAsync(shows, false, ct);
        var version = Version(eventId, item.Currency, shows, orders);
        var blocked = BlockedReason(item.Currency, orders);
        var groups = Enum.GetValues<PayoutStatus>().Select(status =>
        {
            var rows = orders.Where(o => o.PayoutStatus == status).ToArray();
            var amount = Amount(rows);
            return new { status = status.ToString(), orderCount = rows.Length, amountMinor = amount,
                canTransition = blocked is null && rows.Length > 0 && amount is not null
                    && status != PayoutStatus.PayoutConfirmed
                    && (status == PayoutStatus.Calculated || amount > 0) };
        }).ToArray();
        var outstanding = orders.Where(o => o.PayoutStatus != PayoutStatus.PayoutConfirmed).ToArray();
        return Ok(new
        {
            eventId, title = item.Title, organizationId = item.OrganizationId, currency = item.Currency,
            version, blockedReason = blocked, totalOrders = orders.Count,
            outstandingAmountMinor = Amount(outstanding),
            confirmedAmountMinor = Amount(orders.Where(o => o.PayoutStatus == PayoutStatus.PayoutConfirmed)),
            unknownOrderCount = orders.Count(o => o.PayoutStatus is null || o.OrganizerPayableMinor is null),
            groups,
            orders = new { total = orders.Count, page, pageSize,
                items = orders.Skip((page - 1) * pageSize).Take(pageSize).Select(o => new
                {
                    orderId = o.Id, orderStatus = o.Status.ToString(), status = o.PayoutStatus?.ToString(),
                    amountMinor = o.OrganizerPayableMinor, currency = o.Currency,
                    referenceId = o.PayoutReference, confirmedAt = o.PayoutConfirmedAt
                }) }
        });
    }

    [HttpPost("{eventId:guid}/payout/reconcile")]
    [Authorize(Policy = "PrivilegedMfa")]
    public Task<IActionResult> Reconcile(Guid eventId, EventPayoutActionRequest request, CancellationToken ct) =>
        TransitionAsync(eventId, request, PayoutStatus.Calculated, PayoutStatus.Reconciled, ct);

    [HttpPost("{eventId:guid}/payout/schedule")]
    [Authorize(Policy = "PrivilegedMfa")]
    public Task<IActionResult> Schedule(Guid eventId, EventPayoutActionRequest request, CancellationToken ct) =>
        TransitionAsync(eventId, request, PayoutStatus.Reconciled, PayoutStatus.PayoutScheduled, ct);

    [HttpPost("{eventId:guid}/payout/confirm")]
    [Authorize(Policy = "PrivilegedMfa")]
    public Task<IActionResult> Confirm(Guid eventId, EventPayoutActionRequest request, CancellationToken ct) =>
        TransitionAsync(eventId, request, PayoutStatus.PayoutScheduled, PayoutStatus.PayoutConfirmed, ct);

    private async Task<IActionResult> TransitionAsync(Guid eventId, EventPayoutActionRequest request,
        PayoutStatus from, PayoutStatus to, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor) return Unauthorized();
        if (request.ExpectedVersion?.Length != 64 || request.ExpectedOrderCount < 1)
            return BadRequest(new { error = "payout_preview_required" });
        var reference = to == PayoutStatus.PayoutConfirmed ? request.ReferenceId?.Trim() : null;
        if (to == PayoutStatus.PayoutConfirmed && (string.IsNullOrEmpty(reference) || reference.Length > 200))
            return BadRequest(new { error = "payout_reference_required" });
        var item = await catalog.Events.AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId, ct);
        if (item is null) return NotFound();
        var shows = await ShowIdsAsync(eventId, ct);
        await using var transaction = booking.Database.IsRelational() ? await booking.Database.BeginTransactionAsync(ct) : null;
        // Read values under the same ordered row locks used by per-order payout/refund operations.
        var orders = await ReadOrdersAsync(shows, true, ct);
        if (!string.Equals(Version(eventId, item.Currency, shows, orders), request.ExpectedVersion, StringComparison.Ordinal))
            return Conflict(new { error = "event_payout_preview_changed" });
        var blocked = BlockedReason(item.Currency, orders);
        if (blocked is not null) return Conflict(new { error = blocked });
        var targets = orders.Where(o => o.PayoutStatus == from).ToArray();
        var amount = Amount(targets);
        if (targets.Length != request.ExpectedOrderCount || amount != request.ExpectedAmountMinor)
            return Conflict(new { error = "event_payout_preview_changed" });
        if (amount is null || (to is PayoutStatus.PayoutScheduled or PayoutStatus.PayoutConfirmed && amount <= 0))
            return Conflict(new { error = "no_positive_payout_amount" });
        var now = DateTime.UtcNow;
        foreach (var order in targets)
        {
            order.PayoutStatus = to;
            if (to == PayoutStatus.Reconciled) { order.PayoutReconciledAt = now; order.PayoutReconciledBy = actor; }
            else if (to == PayoutStatus.PayoutScheduled) { order.PayoutScheduledAt = now; order.PayoutScheduledBy = actor; }
            else { order.PayoutConfirmedAt = now; order.PayoutConfirmedBy = actor; order.PayoutReference = reference; }
        }
        await booking.SaveChangesAsync(ct);
        var entry = new AuditLogEntry(Guid.NewGuid(), actor, $"payout.event.{to.ToString().ToLowerInvariant()}",
            "event", eventId.ToString("N"), JsonSerializer.Serialize(new
            {
                from = from.ToString(), to = to.ToString(), orderCount = targets.Length,
                amountMinor = amount, currency = item.Currency, referenceId = reference,
                orderIds = targets.Select(o => o.Id), previewVersion = request.ExpectedVersion
            }), HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString(), now);
        if (transaction is not null)
        {
            await audit.WriteInTransactionAsync(entry, (NpgsqlConnection)booking.Database.GetDbConnection(),
                (NpgsqlTransaction)transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
        }
        else await audit.WriteAsync(entry, ct);
        return Ok(new { eventId, orderCount = targets.Length, amountMinor = amount, currency = item.Currency, status = to.ToString(), referenceId = reference });
    }

    private Task<Guid[]> ShowIdsAsync(Guid eventId, CancellationToken ct) =>
        catalog.Shows.Where(s => s.EventId == eventId).Select(s => s.Id).ToArrayAsync(ct);

    private async Task<List<Order>> ReadOrdersAsync(Guid[] shows, bool forUpdate, CancellationToken ct)
    {
        // ponytail: one event's financial rows form the preview fingerprint in memory;
        // move aggregation/fingerprinting to SQL if large-event memory use warrants it.
        if (forUpdate && booking.Database.IsRelational())
        {
            return await booking.Orders.FromSqlRaw("""
                SELECT o.* FROM orders o JOIN holds h ON h."Id" = o."HoldId"
                WHERE h."ShowId" = ANY(@shows)
                  AND (o."PaidAt" IS NOT NULL OR o."Status" IN ('Paid','Refunded','RefundPending','LateSuccessRefundPending'))
                ORDER BY o."Id" FOR UPDATE OF o
                """, new NpgsqlParameter("shows", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = shows })
                .AsTracking().ToListAsync(ct);
        }
        var query = booking.Orders.Where(o => o.Hold != null && shows.Contains(o.Hold.ShowId)
            && (o.PaidAt != null || o.Status == OrderStatus.Paid || o.Status == OrderStatus.Refunded
                || o.Status == OrderStatus.RefundPending || o.Status == OrderStatus.LateSuccessRefundPending));
        return await (forUpdate ? query.AsTracking() : query.AsNoTracking()).OrderBy(o => o.Id).ToListAsync(ct);
    }

    private static long? Amount(IEnumerable<Order> orders)
    {
        var rows = orders.ToArray();
        return rows.Any(o => o.OrganizerPayableMinor is null) ? null : rows.Sum(o => o.OrganizerPayableMinor!.Value);
    }

    private static string? BlockedReason(string currency, IReadOnlyList<Order> orders) =>
        orders.Any(o => o.Currency != currency) ? "event_payout_currency_mismatch"
        : orders.Any(o => o.Status is not (OrderStatus.Paid or OrderStatus.Refunded)) ? "event_payout_unsettled_orders"
        : orders.Any(o => o.PayoutStatus is null || o.OrganizerPayableMinor is null) ? "event_payout_unknown_amount"
        : orders.Any(o => o.OrganizerPayableMinor < 0) ? "event_payout_negative_order" : null;

    private static string Version(Guid eventId, string currency, Guid[] shows, IEnumerable<Order> orders) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId, currency, shows = shows.Order(), orders = orders.OrderBy(o => o.Id).Select(o => new
            {
                o.Id, o.Status, o.Currency, o.OrganizerPayableMinor, o.PayoutStatus,
                o.PayoutReconciledAt, o.PayoutReconciledBy, o.PayoutScheduledAt, o.PayoutScheduledBy,
                o.PayoutConfirmedAt, o.PayoutConfirmedBy, o.PayoutReference
            })
        })));
}
