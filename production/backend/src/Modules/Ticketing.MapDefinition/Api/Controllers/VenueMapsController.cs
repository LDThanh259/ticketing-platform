using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Responses;
using Ticketing.Core.Resources;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;

namespace Ticketing.MapDefinition.Api.Controllers;

/// <summary>
/// Sơ đồ chỗ ngồi theo venue (Map Editor + customer viewer):
///   - GET  public  /api/map/venues/{venueId}        — đọc map config (ảnh nền, sections, rows)
///   - PUT organizer /api/map/venues/{venueId}       — lưu toàn bộ sơ đồ (replace-all)
/// </summary>
[ApiController]
[Route("api/map")]
public class VenueMapsController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<VenueMapsController> _logger;

    public VenueMapsController(
        ICurrentUserContext currentUser,
        ILogger<VenueMapsController> logger)
    {
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// GET /api/map/venues/{venueId} — Public: khách hàng xem sơ đồ của venue.
    /// Trả 404 nếu venue chưa có ảnh nền lẫn section nào.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("venues/{venueId:guid}")]
    public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetVenueMap(
        Guid venueId,
        [FromServices] VenueMapService service,
        CancellationToken ct)
    {
        var map = await service.GetVenueMapAsync(venueId, ct);
        if (map is null)
        {
            return NotFound(ApiResponse<VenueMapDto>.Fail(
                BusinessErrorCodes.NotFound, "Venue chưa có sơ đồ chỗ ngồi."));
        }

        return Ok(ApiResponse<VenueMapDto>.Ok(map));
    }

    /// <summary>
    /// PUT /api/map/venues/{venueId} — Organizer lưu toàn bộ sơ đồ (replace-all).
    /// Dùng permission catalog.events.update (cùng nhóm quyền chỉnh nội dung sự kiện).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [HttpPut("venues/{venueId:guid}")]
    public async Task<ActionResult<ApiResponse<SaveVenueMapResult>>> SaveVenueMap(
        Guid venueId,
        [FromBody] SaveVenueMapRequest request,
        [FromServices] VenueMapService service,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        try
        {
            var result = await service.SaveVenueMapAsync(venueId, request, userId.Value, organizationId.Value, ct);
            _logger.LogInformation(
                "Venue map saved. Venue={VenueId} Sections={Sections} Actor={UserId}",
                venueId, result.Sections.Count, userId);
            return Ok(ApiResponse<SaveVenueMapResult>.Ok(result, "Đã lưu sơ đồ chỗ ngồi."));
        }
        catch (VenueMapValidationException ex)
        {
            return UnprocessableEntity(ApiResponse<SaveVenueMapResult>.Fail(
                BusinessErrorCodes.ValidationError, ex.Message));
        }
        catch (NotFoundException ex)
        {
            return NotFound(ApiResponse<SaveVenueMapResult>.Fail(ex.ErrorCode, "Venue không tồn tại."));
        }
        catch (ForbiddenException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<SaveVenueMapResult>.Fail(ex.ErrorCode, "Không đủ quyền với venue."));
        }
        catch (ConflictException ex)
        {
            return Conflict(ApiResponse<SaveVenueMapResult>.Fail(ex.ErrorCode, ex.Message));
        }
    }

    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [HttpPost("venues/{venueId:guid}/versions")]
    public async Task<ActionResult<ApiResponse<MapVersionView>>> CreateVersion(
        Guid venueId, [FromBody] CreateMapVersionRequest request,
        [FromServices] VenueMapService service, CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        try
        {
            var version = await service.CreateMapVersionAsync(venueId, userId.Value, request.ResourceId, organizationId.Value, ct);
            return StatusCode(StatusCodes.Status201Created, ApiResponse<MapVersionView>.Ok(version));
        }
        catch (VenueMapValidationException ex)
        {
            return UnprocessableEntity(ApiResponse<MapVersionView>.Fail(
                BusinessErrorCodes.ValidationError, ex.Message));
        }
        catch (NotFoundException ex) { return NotFound(ApiResponse<MapVersionView>.Fail(ex.ErrorCode, ex.Message)); }
        catch (ForbiddenException ex) { return StatusCode(403, ApiResponse<MapVersionView>.Fail(ex.ErrorCode, ex.Message)); }
        catch (ConflictException ex) { return Conflict(ApiResponse<MapVersionView>.Fail(ex.ErrorCode, ex.Message)); }
    }
}
