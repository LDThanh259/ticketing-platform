using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Catalog.Api.Controllers;

/// <summary>
/// Quản lý Show — tạo Show cho Event (Draft) và hủy Show.
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Route("api/catalog")]
public class ShowsController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<ShowsController> _logger;

    public ShowsController(
        ICurrentUserContext currentUser,
        ILogger<ShowsController> logger)
    {
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/catalog/events/{eventId}/shows — tạo Show (chỉ khi Event còn Draft).
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [HttpPost("events/{eventId:guid}/shows")]
    public async Task<ActionResult<ApiResponse<ShowDto>>> CreateShow(
        Guid eventId,
        [FromBody] CreateShowRequest request,
        [FromServices] CreateShowCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var show = await handler.HandleAsync(
            new CreateShowCommand(
                eventId, userId.Value, request.StartAt, request.EndAt,
                organizationId.Value, request.ClientId), ct);
        return Ok(ApiResponse<ShowDto>.Ok(show.ToDto(), "Show created."));
    }

    /// <summary>
    /// POST /api/catalog/shows/{showId}/cancel — hủy Show.
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [HttpPost("shows/{showId:guid}/cancel")]
    public async Task<ActionResult<ApiResponse<ShowDto>>> CancelShow(
        Guid showId,
        [FromBody] CancelShowRequest request,
        [FromServices] CancelShowCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var show = await handler.HandleAsync(
            new CancelShowCommand(showId, userId.Value, request.Reason, organizationId.Value), ct);
        return Ok(ApiResponse<ShowDto>.Ok(show.ToDto(), "Show cancelled."));
    }

    [RequirePermission("catalog.shows.manage")]
    [HttpPost("shows/{showId:guid}/map-version")]
    public async Task<ActionResult<ApiResponse<ShowDto>>> AssignMapVersion(
        Guid showId, [FromBody] AssignMapVersionRequest request,
        [FromServices] AssignMapVersionCommandHandler handler, CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        var show = await handler.HandleAsync(new AssignMapVersionCommand(showId, userId.Value, request.MapVersionId, organizationId.Value), ct);
        return Ok(ApiResponse<ShowDto>.Ok(show.ToDto(), "Map version assigned."));
    }
}
