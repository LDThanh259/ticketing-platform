using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Booking.Application.Queries;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Auth;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;

namespace Ticketing.Api.Controllers;

/// <summary>Một vé trong kết quả tìm kiếm của màn check-in thủ công.</summary>
public sealed record OrganizerCheckInTicketDto(
    Guid TicketId,
    Guid ShowId,
    Guid? OrderId,
    string? SeatLabel,
    string? TicketTypeName,
    string? BuyerName,
    string? BuyerEmail,
    string? BuyerPhone,
    TicketStatus Status,
    string? RevokeReason,
    DateTime? CheckedInAt,
    string? CheckInMethod);

/// <summary>Kết quả tìm vé của một suất, kèm metadata sự kiện để dựng màn hình.</summary>
public sealed record OrganizerCheckInSearchDto(
    OrganizerEventHeaderDto Event,
    IReadOnlyList<OrganizerShowRefDto> Shows,
    Guid? ShowId,
    IReadOnlyList<OrganizerCheckInTicketDto> Items,
    bool Truncated);

/// <summary>Body của lệnh check-in thủ công.</summary>
public sealed record OrganizerManualCheckInRequest(Guid ShowId);

/// <summary>
/// Check-in thủ công của Ban tổ chức: tìm vé của một suất theo mã vé, mã đơn, email, tên, số
/// điện thoại hoặc ghế, rồi nhận vé theo <c>ticketId</c> mà không cần quét QR.
///
/// <para><b>Vì sao ở API host.</b> Dữ liệu nằm ở bốn module: vé ở Ticketing, người mua ở Booking,
/// trạng thái đã vào cổng ở Admission, quyền sở hữu sự kiện ở Catalog. Như
/// <see cref="OrganizerEventReportsController"/>, mỗi module chỉ đọc bảng của chính nó và nhận tập
/// <c>showId</c> đã được chốt sở hữu.</para>
///
/// <para><b>Quyền.</b> <c>admission.checkin.manual</c> theo tổ chức, cộng với sự kiện phải thuộc
/// đúng organizer + organization hiện tại (<c>GetMyEventAsync</c>, 404 nếu không). Lệnh ghi đi qua
/// <see cref="ManualCheckInService"/>: cùng khoá vé, cùng chặn vé thu hồi và vé đã vào cổng như
/// quét QR, và lưu <c>Method = Manual</c> cùng người thao tác.</para>
///
/// <para><b>PII.</b> Tên người mua hiện đầy đủ để nhận ra khách tại cửa; email chỉ hiện đầy đủ
/// với <c>catalog.events.attendees.email.read</c>, số điện thoại chỉ hiện ba số cuối. Tìm theo
/// email phải gõ đúng cả địa chỉ, nên không dò được danh sách email.</para>
/// </summary>
[ApiController]
[Route("api/catalog/events/mine/{eventId:guid}/check-in")]
[Produces("application/json")]
public sealed class OrganizerEventCheckInController(
    OrganizerEventQueries eventQueries,
    OrganizerTicketQueries tickets,
    OrganizerOrderQueries orders,
    OrganizerCheckInQueries checkIns,
    ManualCheckInService manualCheckIn,
    ICurrentUserContext currentUser,
    IOrgPermissionEvaluator permissions,
    IAuditLogService auditLog,
    EventScope? eventScope = null) : ControllerBase
{
    public const string ManualCheckInPermission = "admission.checkin.manual";
    private const string AttendeeEmailReadPermission = "catalog.events.attendees.email.read";
    public const int MaxResults = 50;

    /// <summary>
    /// Tìm vé của một suất. <c>q</c> rỗng chỉ trả metadata sự kiện và danh sách suất. Không có
    /// <c>showId</c> thì dùng suất đầu tiên; suất ngoài sự kiện trả 404.
    /// </summary>
    [EventPermission(EventPermissions.CheckInManual)]
    [HttpGet("tickets")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission(ManualCheckInPermission)]
    public async Task<ActionResult<ApiResponse<OrganizerCheckInSearchDto>>> SearchTickets(
        Guid eventId, Guid? showId = null, string? q = null, CancellationToken ct = default)
    {
        if (q?.Length > 100) return BadRequest();
        var scope = await ResolveAsync(eventId, ct);
        var shows = scope.Event.Shows
            .OrderBy(s => s.StartAt)
            .Select(s => new OrganizerShowRefDto(s.Id, s.StartAt, s.EndAt, s.Status))
            .ToList();
        var selectedShowId = showId ?? shows.FirstOrDefault()?.ShowId;
        if (showId is { } requested && !scope.ShowIds.Contains(requested))
            throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");

        var needle = q?.Trim() ?? "";
        if (selectedShowId is not Guid show || needle.Length < 2)
            return Ok(ApiResponse<OrganizerCheckInSearchDto>.Ok(
                new OrganizerCheckInSearchDto(Header(scope.Event), shows, selectedShowId, [], false)));

        var fullEmail = await CanReadEmailsAsync(eventId, scope.UserId, scope.OrganizationId, ct);

        // Tìm kiếm trả PII người mua: ghi audit như màn người tham dự, không ghi chuỗi tìm kiếm.
        await auditLog.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), scope.UserId, "admission.checkin.manual.search", "event_attendees", eventId.ToString("D"),
            AuditLog.Metadata(("organizationId", scope.OrganizationId), ("showId", show)),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers["User-Agent"].ToString(), DateTime.UtcNow), ct);

        var buyerItems = await orders.FindOrderItemIdsForCheckInAsync(show, needle, 500, ct);
        var rows = await tickets.SearchShowTicketsAsync(show, needle, buyerItems, MaxResults + 1, ct);
        var truncated = rows.Count > MaxResults;
        var page = rows.Take(MaxResults).ToList();

        var items = await BuildItemsAsync(page, fullEmail, ct);
        return Ok(ApiResponse<OrganizerCheckInSearchDto>.Ok(
            new OrganizerCheckInSearchDto(Header(scope.Event), shows, show, items, truncated)));
    }

    /// <summary>
    /// Check-in thủ công một vé. 200 kèm dòng vé đã cập nhật; 409 <c>TICKET_ALREADY_USED</c>
    /// (kèm <c>firstCheckedInAt</c>), 409 <c>TICKET_REVOKED</c>, 409 <c>SHOW_CANCELLED</c> hoặc
    /// 404 <c>TICKET_NOT_FOUND</c> khi vé không thuộc suất đã chọn.
    /// </summary>
    [EventPermission(EventPermissions.CheckInManual)]
    [HttpPost("tickets/{ticketId:guid}")]
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission(ManualCheckInPermission)]
    public async Task<IActionResult> CheckIn(
        Guid eventId, Guid ticketId, [FromBody] OrganizerManualCheckInRequest request, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(eventId, ct);
        if (request.ShowId == Guid.Empty || !scope.ShowIds.Contains(request.ShowId))
            throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");

        var result = await manualCheckIn.ExecuteAsync(
            request.ShowId, ticketId, scope.UserId, HttpContext.TraceIdentifier, ct);

        await auditLog.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), scope.UserId, "admission.checkin.manual", "ticket", ticketId.ToString("D"),
            AuditLog.Metadata(("organizationId", scope.OrganizationId), ("eventId", eventId),
                ("showId", request.ShowId), ("result", result.Code.ToString())),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers["User-Agent"].ToString(), DateTime.UtcNow), ct);

        if (result.Code != CheckInResultCode.Accepted)
            return StatusCode(result.Status, result.Body);

        var fullEmail = await CanReadEmailsAsync(eventId, scope.UserId, scope.OrganizationId, ct);
        var row = (await tickets.SearchShowTicketsAsync(request.ShowId, ticketId.ToString("D"), [], 1, ct))
            .SingleOrDefault(r => r.TicketId == ticketId);
        var items = row is null ? [] : await BuildItemsAsync([row], fullEmail, ct);
        return Ok(ApiResponse<OrganizerCheckInTicketDto?>.Ok(items.FirstOrDefault()));
    }

    private async Task<IReadOnlyList<OrganizerCheckInTicketDto>> BuildItemsAsync(
        IReadOnlyList<OrganizerTicketQueries.Row> rows, bool fullEmail, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var buyers = await orders.GetCheckInBuyersAsync([.. rows.Select(r => r.OrderItemId)], ct);
        var accepted = await checkIns.GetTicketCheckInsAsync([.. rows.Select(r => r.TicketId)], ct);

        return [.. rows.Select(ticket =>
        {
            var buyer = buyers.GetValueOrDefault(ticket.OrderItemId);
            var checkIn = accepted.GetValueOrDefault(ticket.TicketId);
            return new OrganizerCheckInTicketDto(
                ticket.TicketId,
                ticket.ShowId,
                buyer?.OrderId,
                ticket.SeatLabel,
                buyer?.TicketTypeName,
                string.IsNullOrWhiteSpace(buyer?.BuyerFullName) ? null : buyer.BuyerFullName.Trim(),
                fullEmail ? buyer?.BuyerEmail : MaskEmail(buyer?.BuyerEmail),
                MaskPhone(buyer?.BuyerPhone),
                ticket.Status,
                ticket.RevokeReason,
                checkIn?.CheckedInAt,
                checkIn?.Method.ToString());
        })];
    }

    private async Task<Scope> ResolveAsync(Guid eventId, CancellationToken ct)
    {
        var userId = currentUser.UserId
            ?? throw new UnauthorizedException(BusinessErrorCodes.Unauthorized, "Authenticated user id is required.");
        var organizationId = OrganizationContext.TryRead(HttpContext)
            ?? throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        if (eventScope?.MembershipEnabled == true)
            await eventScope.AuthorizeAsync(eventId, userId, organizationId, EventPermissions.CheckInManual, ct);
        var eventDto = await eventQueries.GetMyEventAsync(eventId, userId, organizationId, ct);
        return new Scope(eventDto, [.. eventDto.Shows.Select(s => s.Id)], userId, organizationId);
    }

    private static OrganizerEventHeaderDto Header(EventDto e) => new(
        e.Id, e.Title, e.Status, e.Currency, e.StartAt, e.EndAt, e.Shows.Count, e.TimeZone);

    /// <summary>Như báo cáo người tham dự: quyền tổ chức, hoặc quyền cấp sự kiện khi flag bật.</summary>
    private async Task<bool> CanReadEmailsAsync(Guid eventId, Guid userId, Guid organizationId, CancellationToken ct) =>
        await permissions.HasPermissionAsync(userId, AttendeeEmailReadPermission, organizationId, ct)
        || (eventScope?.MembershipEnabled == true
            && await eventScope.CanAsync(eventId, userId, EventPermissions.AttendeesEmailRead, ct));

    internal static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        return at <= 0 || at == email.Length - 1 ? "***" : $"{email[0]}***{email[at..]}";
    }

    /// <summary>Chỉ giữ ba số cuối: đủ để đối chiếu với khách, không đủ để gọi.</summary>
    internal static string? MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length < 4 ? "***" : $"*** *** {digits[^3..]}";
    }

    private sealed record Scope(EventDto Event, Guid[] ShowIds, Guid UserId, Guid OrganizationId);
}
