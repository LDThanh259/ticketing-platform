using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Identity;
using Ticketing.Infrastructure.Auth;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Api.Controllers;

/// <summary>Tác động của việc hủy một sự kiện, để ban tổ chức xác nhận trước khi hủy.</summary>
/// <param name="Version">UpdatedAt hiện tại; gửi lại ở <c>expectedUpdatedAt</c> hoặc <c>If-Match</c> khi hủy.</param>
/// <param name="RefundTotalMinor">Tổng các lần thanh toán sẽ được hoàn, đúng tập mà luồng hoàn tiền khi hủy
/// chọn: lần thanh toán <c>Paid</c> của đơn <c>Paid</c>. Đã gồm phí người mua đã trả.</param>
/// <param name="PendingPaymentOrders">Đơn đang chờ thanh toán: không bị trừ tiền nếu chưa trả; nếu khách trả
/// sau khi hủy, khoản đó được hoàn theo luồng thanh toán muộn.</param>
public sealed record OrganizerCancelPreviewDto(
    Guid EventId,
    EventStatus Status,
    bool CanCancel,
    DateTime Version,
    int PaidOrders,
    int TicketsIssued,
    int PendingPaymentOrders,
    long RefundTotalMinor,
    string Currency,
    int RefundablePayments);

[ApiController]
[Route("api/catalog/events/mine/{eventId:guid}")]
[Produces("application/json")]
public sealed class OrganizerEventCancellationController(
    CatalogDbContext catalog,
    BookingDbContext booking,
    PaymentDbContext payment,
    TicketingDbContext ticketing,
    IBookingPaymentState bookingPayments,
    ICurrentUserContext currentUser,
    EventScope? eventScope = null) : ControllerBase
{
    [EventPermission(EventPermissions.Cancel)]
    [HttpGet("cancel-preview")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.cancel")]
    public async Task<ActionResult<ApiResponse<OrganizerCancelPreviewDto>>> GetCancelPreview(Guid eventId, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor || OrganizationContext.TryRead(HttpContext) is not Guid organizationId)
            return Forbid();

        // Sự kiện ngoài phạm vi trả 404 như không tồn tại, giống mọi endpoint /mine/{eventId}.
        var membership = eventScope?.MembershipEnabled == true;
        if (membership)
            await eventScope!.AuthorizeAsync(eventId, actor, organizationId, EventPermissions.Cancel, ct);
        var ev = await catalog.Events.AsNoTracking()
            .Where(e => e.Id == eventId && (membership || e.OrganizerId == actor) && e.OrganizationId == organizationId)
            .Select(e => new { e.Id, e.Status, e.UpdatedAt, e.Currency })
            .SingleOrDefaultAsync(ct);
        if (ev is null) return NotFound();

        var showIds = await catalog.Shows.AsNoTracking().Where(s => s.EventId == eventId).Select(s => s.Id).ToArrayAsync(ct);
        var paidOrderIds = showIds.Length == 0 ? [] : await bookingPayments.GetPaidOrderIdsByShowIdsAsync(showIds, ct);
        var refundable = paidOrderIds.Count == 0
            ? []
            : await payment.PaymentAttempts.AsNoTracking()
                .Where(p => paidOrderIds.Contains(p.OrderId) && p.Status == PaymentStatus.Paid)
                .Select(p => new { p.AmountMinor, p.Currency })
                .ToListAsync(ct);
        var now = DateTime.UtcNow;
        var pending = showIds.Length == 0 ? 0 : await booking.Orders.AsNoTracking()
            .CountAsync(o => o.Hold != null && showIds.Contains(o.Hold.ShowId)
                && o.Status == OrderStatus.PendingPayment && o.ExpiresAt > now, ct);
        var tickets = showIds.Length == 0 ? 0 : await ticketing.Tickets.AsNoTracking()
            .CountAsync(t => showIds.Contains(t.ShowId) && t.Status == TicketStatus.Issued, ct);

        return Ok(ApiResponse<OrganizerCancelPreviewDto>.Ok(new OrganizerCancelPreviewDto(
            ev.Id,
            ev.Status,
            ev.Status is EventStatus.Draft or EventStatus.PendingReview or EventStatus.Published,
            DateTime.SpecifyKind(ev.UpdatedAt, DateTimeKind.Utc),
            paidOrderIds.Count,
            tickets,
            pending,
            refundable.Sum(p => p.AmountMinor),
            refundable.Select(p => p.Currency).FirstOrDefault() ?? ev.Currency,
            refundable.Count)));
    }
}
