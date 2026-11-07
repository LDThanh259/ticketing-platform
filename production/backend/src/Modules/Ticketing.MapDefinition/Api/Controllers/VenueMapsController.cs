using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Responses;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Domain;

namespace Ticketing.MapDefinition.Api.Controllers;

/// <summary>
/// Sơ đồ chỗ ngồi theo venue (Map Editor + customer viewer):
///   - GET  organizer /api/map/venues/{venueId}     — đọc live map config (ảnh nền, sections, rows)
///   - PUT organizer /api/map/venues/{venueId}       — lưu toàn bộ sơ đồ (replace-all)
/// </summary>
[ApiController]
[Route("api/map")]
public class VenueMapsController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<VenueMapsController> _logger;
    private readonly IAuthorizationDecisionService _authorization;

    public VenueMapsController(
        ICurrentUserContext currentUser,
        ILogger<VenueMapsController> logger,
        IAuthorizationDecisionService authorization)
    {
        _currentUser = currentUser;
        _logger = logger;
        _authorization = authorization;
    }

    /// <summary>
    /// GET /api/map/venues/{venueId} — authenticated organizers read private/live maps.
    /// Anonymous callers must use the show-scoped map endpoint; the mutable live map
    /// is intentionally not available by venue ID.
    /// </summary>
    [Authorize]
    [RequirePermission("catalog.events.update")]
    [HttpGet("venues/{venueId:guid}")]
    public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetVenueMap(
        Guid venueId,
        [FromServices] VenueMapService service,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        try
        {
            VenueMapDto? map;
            if (userId is null)
            {
                map = await service.GetPublicVenueMapAsync(venueId, ct);
            }
            else
            {
                var organizationId = OrganizationContext.TryRead(HttpContext);
                if (organizationId is null) return Forbid();
                if (!await _authorization.HasPermissionAsync(
                        userId.Value, "catalog.events.update", organizationId, ct))
                    return Forbid();
                map = await service.GetVenueMapAsync(venueId, userId.Value, organizationId.Value, ct);
            }

            if (map is null)
            {
                return NotFound(ApiResponse<VenueMapDto>.Fail(
                    BusinessErrorCodes.NotFound, "Venue chưa có sơ đồ chỗ ngồi."));
            }

            return Ok(ApiResponse<VenueMapDto>.Ok(map));
        }
        catch (NotFoundException ex)
        {
            return NotFound(ApiResponse<VenueMapDto>.Fail(ex.ErrorCode, ex.Message));
        }
        catch (ForbiddenException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<VenueMapDto>.Fail(ex.ErrorCode, ex.Message));
        }
    }

    /// <summary>
    /// GET /api/map/versions/{versionId} — authenticated organizers read owned snapshots;
    /// anonymous viewers only see snapshots assigned to a public show.
    /// </summary>
    [AllowAnonymous]
    [RequirePermission("catalog.events.update")]
    [HttpGet("versions/{versionId:guid}")]
    public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetMapVersion(
        Guid versionId,
        [FromServices] VenueMapService service,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        try
        {
            VenueMapDto? map;
            if (userId is null)
            {
                map = await service.GetPublicMapVersionAsync(versionId, ct);
            }
            else
            {
                var organizationId = OrganizationContext.TryRead(HttpContext);
                if (organizationId is null) return Forbid();
                if (!await _authorization.HasPermissionAsync(
                        userId.Value, "catalog.events.update", organizationId, ct))
                    return Forbid();
                map = await service.GetMapVersionAsync(versionId, userId.Value, organizationId.Value, ct);
            }

            if (map is null)
            {
                return NotFound(ApiResponse<VenueMapDto>.Fail(
                    BusinessErrorCodes.NotFound, "Map version không tồn tại hoặc snapshot không hợp lệ."));
            }
            return Ok(ApiResponse<VenueMapDto>.Ok(map));
        }
        catch (NotFoundException ex)
        {
            return NotFound(ApiResponse<VenueMapDto>.Fail(ex.ErrorCode, ex.Message));
        }
        catch (ForbiddenException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<VenueMapDto>.Fail(ex.ErrorCode, ex.Message));
        }
    }

    /// <summary>
    /// PUT /api/map/venues/{venueId} — Organizer lưu toàn bộ sơ đồ (replace-all).
    /// Dùng permission catalog.events.update (cùng nhóm quyền chỉnh nội dung sự kiện).
    /// Yêu cầu đúng một If-Match version cụ thể; wildcard, weak ETag và nhiều giá trị bị từ chối.
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [HttpPut("venues/{venueId:guid}")]
    [RequestSizeLimit(MapDefinitionLimits.MaxRequestBodyBytes)]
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
            var ifMatch = Request.Headers.IfMatch;
            if (ifMatch.Count == 0)
            {
                return StatusCode(StatusCodes.Status428PreconditionRequired,
                    ApiResponse<SaveVenueMapResult>.Fail(
                        BusinessErrorCodes.ValidationError, "If-Match là bắt buộc khi lưu sơ đồ."));
            }
            if (ifMatch.Count != 1 || string.IsNullOrWhiteSpace(ifMatch[0]))
            {
                return BadRequest(ApiResponse<SaveVenueMapResult>.Fail(
                    BusinessErrorCodes.ValidationError, "If-Match không hợp lệ."));
            }

            var raw = ifMatch[0]!.Trim();
            if (raw.Equals("*", StringComparison.Ordinal)
                || raw.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(ApiResponse<SaveVenueMapResult>.Fail(
                    BusinessErrorCodes.ValidationError, "If-Match phải là một version cụ thể; wildcard/weak ETag không được hỗ trợ."));
            }
            var token = raw;
            if (token.Length >= 2 && token[0] == '"' && token[^1] == '"')
                token = token[1..^1];
            if (token.Contains('"'))
            {
                return BadRequest(ApiResponse<SaveVenueMapResult>.Fail(
                    BusinessErrorCodes.ValidationError, "If-Match không hợp lệ."));
            }
            if (!long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ifMatchVersion)
                || ifMatchVersion < 0)
            {
                return BadRequest(ApiResponse<SaveVenueMapResult>.Fail(
                    BusinessErrorCodes.ValidationError, "If-Match không hợp lệ."));
            }
            if (request.ExpectedVersion is { } bodyVersion && bodyVersion != ifMatchVersion)
            {
                return BadRequest(ApiResponse<SaveVenueMapResult>.Fail(
                    BusinessErrorCodes.ValidationError, "If-Match và expectedVersion không khớp."));
            }
            request = request with { ExpectedVersion = ifMatchVersion };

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
    [RequestSizeLimit(MapDefinitionLimits.MaxRequestBodyBytes)]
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
            var version = await service.CreateMapVersionAsync(
                venueId,
                userId.Value,
                request.ResourceId,
                organizationId.Value,
                request.ExpectedVersion,
                ct,
                request.Snapshot,
                request.SourceEventId);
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
