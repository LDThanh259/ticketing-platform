using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auth;

namespace Ticketing.Catalog.Api.Controllers;

/// <summary>
/// API điều phối nạp ngữ cảnh và lưu bản nháp server cho Map Editor.
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Route("api/catalog")]
public class EditorController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;

    public EditorController(ICurrentUserContext currentUser)
    {
        _currentUser = currentUser;
    }

    /// <summary>
    /// GET /api/catalog/events/{eventId}/editor — Tải toàn bộ ngữ cảnh khởi chạy Map Editor.
    /// </summary>
    [RequirePermission("catalog.events.update")]
    [EventPermission(EventPermissions.MapsEdit)]
    [HttpGet("events/{eventId:guid}/editor")]
    public async Task<ActionResult<ApiResponse<EventEditorDto>>> GetEventEditor(
        Guid eventId,
        [FromServices] EditorQueries queries,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var editorData = await queries.GetEventEditorAsync(
            new GetEventEditorQuery(eventId, userId.Value, organizationId.Value), ct);

        return Ok(ApiResponse<EventEditorDto>.Ok(editorData));
    }

    /// <summary>
    /// PUT /api/catalog/events/{eventId}/editor/draft — Lưu bản nháp đang chỉnh dở lên máy chủ.
    /// </summary>
    [RequirePermission("catalog.events.update")]
    [EventPermission(EventPermissions.MapsEdit)]
    [HttpPut("events/{eventId:guid}/editor/draft")]
    public async Task<ActionResult<ApiResponse<SaveEventDraftResponse>>> SaveEventDraft(
        Guid eventId,
        [FromBody] SaveEventDraftRequest request,
        [FromServices] SaveEventDraftCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var result = await handler.HandleAsync(
            new SaveEventDraftCommand(
                eventId,
                request.ExpectedRevision,
                request.SchemaVersion,
                request.DraftJson,
                userId.Value,
                organizationId.Value), ct);

        return Ok(ApiResponse<SaveEventDraftResponse>.Ok(result, "Đã lưu bản nháp lên máy chủ."));
    }
}
