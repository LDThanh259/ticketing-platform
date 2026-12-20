using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Auth;

namespace Ticketing.Api.Controllers;

public sealed record ConfirmPayoutRequest(string? ReferenceId);

[ApiController]
[Route("api/admin/financial/orders")]
[Authorize(Policy = "RequirePermission")]
[RequirePermission("financial.payouts.manage.global")]
[Produces("application/json")]
public sealed class OrganizerPayoutsController(
    BookingDbContext db,
    ICurrentUserContext currentUser,
    IAuditLogService audit) : ControllerBase
{
    [HttpGet("{orderId:guid}/payout")]
    public async Task<IActionResult> Get(Guid orderId, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        return order is null ? NotFound() : Ok(View(order));
    }

    [HttpPost("{orderId:guid}/payout/reconcile")]
    [Authorize(Policy = "PrivilegedMfa")]
    public Task<IActionResult> Reconcile(Guid orderId, CancellationToken ct) =>
        Transition(orderId, PayoutStatus.Calculated, PayoutStatus.Reconciled, ct);

    [HttpPost("{orderId:guid}/payout/schedule")]
    [Authorize(Policy = "PrivilegedMfa")]
    public Task<IActionResult> Schedule(Guid orderId, CancellationToken ct) =>
        Transition(orderId, PayoutStatus.Reconciled, PayoutStatus.PayoutScheduled, ct);

    [HttpPost("{orderId:guid}/payout/confirm")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Confirm(Guid orderId, ConfirmPayoutRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ReferenceId) || request.ReferenceId.Trim().Length > 200)
            return BadRequest(new { error = "payout_reference_required" });
        if (currentUser.UserId is not Guid actor) return Unauthorized();

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (transaction is not null) await LockOrderAsync(orderId, ct);
        var order = await db.Orders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null) return NotFound();
        if (order.Status is not OrderStatus.Paid and not OrderStatus.Refunded)
            return Conflict(new { error = "order_not_settled" });
        if (order.PayoutStatus != PayoutStatus.PayoutScheduled)
            return Conflict(new { error = "invalid_payout_transition", currentStatus = order.PayoutStatus?.ToString() });

        order.PayoutStatus = PayoutStatus.PayoutConfirmed;
        order.PayoutConfirmedAt = DateTime.UtcNow;
        order.PayoutConfirmedBy = actor;
        order.PayoutReference = request.ReferenceId.Trim();
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        await WriteAuditAsync("payout.confirmed", order, ct);
        return Ok(View(order));
    }

    private async Task<IActionResult> Transition(Guid orderId, PayoutStatus from, PayoutStatus to, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor) return Unauthorized();

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (transaction is not null) await LockOrderAsync(orderId, ct);
        var order = await db.Orders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null) return NotFound();
        if (order.Status is not OrderStatus.Paid and not OrderStatus.Refunded)
            return Conflict(new { error = "order_not_settled" });
        if (order.PayoutStatus != from || order.OrganizerPayableMinor is null)
            return Conflict(new { error = order.PayoutStatus is null ? "payout_unknown" : "invalid_payout_transition", currentStatus = order.PayoutStatus?.ToString() });
        if (to == PayoutStatus.PayoutScheduled && order.OrganizerPayableMinor <= 0)
            return Conflict(new { error = "no_positive_payout_amount" });

        order.PayoutStatus = to;
        if (to == PayoutStatus.Reconciled)
        {
            order.PayoutReconciledAt = DateTime.UtcNow;
            order.PayoutReconciledBy = actor;
        }
        else
        {
            order.PayoutScheduledAt = DateTime.UtcNow;
            order.PayoutScheduledBy = actor;
        }
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        await WriteAuditAsync(to == PayoutStatus.Reconciled ? "payout.reconciled" : "payout.scheduled", order, ct);
        return Ok(View(order));
    }

    private async Task LockOrderAsync(Guid orderId, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Payout transaction has not started.");
        await using var command = new NpgsqlCommand(
            """SELECT "Id" FROM "orders" WHERE "Id" = @id FOR UPDATE""",
            (NpgsqlConnection)db.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction());
        command.Parameters.AddWithValue("id", orderId);
        await command.ExecuteScalarAsync(ct);
    }

    private static object View(Order order) => new
    {
        orderId = order.Id,
        amountMinor = order.OrganizerPayableMinor,
        currency = order.Currency,
        status = order.PayoutStatus?.ToString(),
        payoutReference = order.PayoutStatus == PayoutStatus.PayoutConfirmed ? order.PayoutReference : null,
        confirmedBy = order.PayoutStatus == PayoutStatus.PayoutConfirmed ? order.PayoutConfirmedBy : null,
        confirmedAt = order.PayoutStatus == PayoutStatus.PayoutConfirmed ? order.PayoutConfirmedAt : null
    };

    private Task WriteAuditAsync(string action, Order order, CancellationToken ct) =>
        audit.WriteAsync(new AuditLogEntry(Guid.NewGuid(), currentUser.UserId, action, "order", order.Id.ToString("N"),
            JsonSerializer.Serialize(new { order.OrganizerPayableMinor, order.Currency, order.PayoutStatus, order.PayoutReference }),
            HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString(), DateTime.UtcNow), ct);
}
