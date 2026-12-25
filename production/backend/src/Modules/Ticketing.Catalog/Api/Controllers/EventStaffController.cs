using Ticketing.Core.Models.Paging;
using Ticketing.Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Application.EventMembers;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Responses;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auth;

namespace Ticketing.Catalog.Api.Controllers;

public sealed record AssignEventMemberBody(Guid UserId, IReadOnlyList<string> Roles, DateTime? ExpiresAt);

/// <param name="ClearExpiry">True để bỏ hạn; <c>ExpiresAt</c> null mà không bật cờ này là giữ hạn cũ.</param>
public sealed record UpdateEventMemberBody(IReadOnlyList<string>? Roles, DateTime? ExpiresAt, bool ClearExpiry, int RowVersion);

/// <summary>
/// Nhân sự sự kiện (Đợt 1: thành viên BTC nội bộ). Quyền xét ở cấp sự kiện qua
/// <see cref="IEventAccessEvaluator"/>, không qua quyền tổ chức trên header: quản lý sự kiện được
/// giao không có quyền tổ chức nào nhưng vẫn phải gọi được API của sự kiện mình.
/// <para>Không có quyền nào trên sự kiện thì trả 404 như sự kiện không tồn tại, để không lộ sự
/// kiện của tổ chức khác. Có quyền khác nhưng thiếu quyền cần thì trả 403.</para>
/// </summary>
[ApiController]
[Authorize]
[Route("api/catalog/events")]
public sealed class EventStaffController(
    ICurrentUserContext currentUser,
    IEventAccessEvaluator access,
    IFeatureFlags features) : ControllerBase
{
    private const int DefaultAssignedPageSize = 50;
    private const int MaxAssignedPageSize = 100;

    /// <summary>
    /// GET /api/catalog/events/assigned — sự kiện người dùng có quyền, theo mọi nguồn. Sắp xếp theo
    /// tên rồi id tại DB, phân trang trước khi tính quyền; quyền của cả trang tính một lượt.
    /// </summary>
    [HttpGet("assigned")]
    public async Task<ActionResult<ApiResponse<PagedResult<EventAccessDto>>>> GetAssigned(
        [FromServices] CatalogDbContext db, int page = 1, int pageSize = DefaultAssignedPageSize, CancellationToken ct = default)
    {
        var userId = RequireUser();
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxAssignedPageSize);
        var organizationId = OrganizationContext.TryRead(HttpContext);
        var ids = new HashSet<Guid>(await access.AccessibleEventIdsAsync(userId, organizationId, EventPermissions.Read, ct));
        ids.UnionWith(await access.AccessibleEventIdsAsync(userId, organizationId, EventPermissions.ScannerEligible, ct));
        if (ids.Count == 0)
            return Ok(ApiResponse<PagedResult<EventAccessDto>>.Ok(PagedResult<EventAccessDto>.Empty(page, pageSize)));

        var idList = ids.ToArray();
        var pageIds = await db.Events.AsNoTracking()
            .Where(e => idList.Contains(e.Id))
            .OrderBy(e => e.Title).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => e.Id)
            .ToListAsync(ct);
        var items = (await access.GetAccessManyAsync(userId, pageIds, ct))
            .Where(dto => dto.Permissions.Count > 0)
            .ToArray();
        return Ok(ApiResponse<PagedResult<EventAccessDto>>.Ok(
            new PagedResult<EventAccessDto>(items, ids.Count, page, pageSize)));
    }

    /// <summary>GET /api/catalog/events/{eventId}/access — quyền của người dùng trên sự kiện.</summary>
    [HttpGet("{eventId:guid}/access")]
    public async Task<ActionResult<ApiResponse<EventAccessDto>>> GetAccess(Guid eventId, CancellationToken ct)
    {
        var dto = await access.GetAccessAsync(RequireUser(), eventId, ct);
        if (dto is null) throw EventNotFound();
        return Ok(ApiResponse<EventAccessDto>.Ok(dto));
    }

    [HttpGet("{eventId:guid}/members")]
    public async Task<ActionResult<ApiResponse<EventMemberListDto>>> ListMembers(
        Guid eventId, [FromServices] EventMembershipService members, CancellationToken ct)
    {
        await RequireStaffManagerAsync(eventId, ct);
        return Ok(ApiResponse<EventMemberListDto>.Ok(await members.ListAsync(eventId, ct)));
    }

    [HttpGet("{eventId:guid}/members/candidates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EventMemberCandidateDto>>>> ListCandidates(
        Guid eventId, [FromServices] EventMembershipService members, CancellationToken ct)
    {
        await RequireStaffManagerAsync(eventId, ct);
        return Ok(ApiResponse<IReadOnlyList<EventMemberCandidateDto>>.Ok(await members.ListCandidatesAsync(eventId, ct)));
    }

    [HttpPost("{eventId:guid}/members")]
    public async Task<ActionResult<ApiResponse<EventMemberDto>>> Assign(
        Guid eventId, [FromBody] AssignEventMemberBody body, [FromServices] EventMembershipService members, CancellationToken ct)
    {
        var actor = await RequireStaffManagerAsync(eventId, ct);
        var created = await members.AssignInternalAsync(
            eventId, new AssignEventMemberRequest(body.UserId, body.Roles ?? [], body.ExpiresAt), actor, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<EventMemberDto>.Ok(created, "Event staff member assigned."));
    }

    [HttpPatch("{eventId:guid}/members/{memberId:guid}")]
    public async Task<ActionResult<ApiResponse<EventMemberDto>>> Update(
        Guid eventId, Guid memberId, [FromBody] UpdateEventMemberBody body,
        [FromServices] EventMembershipService members, CancellationToken ct)
    {
        var actor = await RequireStaffManagerAsync(eventId, ct);
        var updated = await members.UpdateAsync(
            eventId, memberId, new UpdateEventMemberRequest(body.Roles, body.ExpiresAt, body.ClearExpiry, body.RowVersion), actor, ct);
        return Ok(ApiResponse<EventMemberDto>.Ok(updated, "Event staff member updated."));
    }

    /// <summary>
    /// DELETE /api/catalog/events/{eventId}/members/{memberId}?rowVersion=N — thu hồi. Với
    /// <c>dryRun=true</c> chỉ trả số ca trực sẽ bị ảnh hưởng để giao diện hỏi xác nhận.
    /// </summary>
    [HttpDelete("{eventId:guid}/members/{memberId:guid}")]
    public async Task<ActionResult<ApiResponse<RevokeEventMemberResult>>> Revoke(
        Guid eventId, Guid memberId, [FromQuery] int rowVersion, [FromQuery] bool dryRun,
        [FromServices] EventMembershipService members, CancellationToken ct)
    {
        var actor = await RequireStaffManagerAsync(eventId, ct);
        var result = await members.RevokeAsync(eventId, memberId, rowVersion, actor, ct, dryRun);
        return Ok(ApiResponse<RevokeEventMemberResult>.Ok(result, dryRun ? null : "Event staff member revoked."));
    }

    /// <summary>GET /api/catalog/events/{eventId}/staff — người xếp được ca soát vé.</summary>
    [HttpGet("{eventId:guid}/staff")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EventStaffMemberDto>>>> ListScanners(
        Guid eventId, [FromServices] IEventStaffDirectory staff, CancellationToken ct)
    {
        RequireEnabled();
        await RequireAsync(eventId, EventPermissions.GatesManage, ct);
        return Ok(ApiResponse<IReadOnlyList<EventStaffMemberDto>>.Ok(await staff.ListEligibleScannersAsync(eventId, ct)));
    }

    private Guid RequireUser() =>
        currentUser.UserId ?? throw new UnauthorizedException();

    private void RequireEnabled()
    {
        if (!features.IsEnabled(FeatureNames.EventMembershipV1))
            throw new NotFoundException(BusinessErrorCodes.EventMembershipDisabled, "Event staff management is not enabled.");
    }

    private async Task<Guid> RequireStaffManagerAsync(Guid eventId, CancellationToken ct)
    {
        RequireEnabled();
        return await RequireAsync(eventId, EventPermissions.StaffManage, ct);
    }

    private async Task<Guid> RequireAsync(Guid eventId, string permission, CancellationToken ct)
    {
        var userId = RequireUser();
        var dto = await access.GetAccessAsync(userId, eventId, ct);
        if (dto is null || dto.Permissions.Count == 0) throw EventNotFound();
        if (!dto.Has(permission)) throw new ForbiddenException();
        return userId;
    }

    private static NotFoundException EventNotFound() =>
        new(BusinessErrorCodes.EventNotFound, "Event not found.");
}
