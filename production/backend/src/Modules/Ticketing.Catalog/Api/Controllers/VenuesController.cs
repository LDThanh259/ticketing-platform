using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Catalog.Api.Controllers;

/// <summary>
/// Quản lý Venue — địa điểm tổ chức sự kiện offline.
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Route("api/catalog")]
public class VenuesController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<VenuesController> _logger;

    public VenuesController(
        ICurrentUserContext currentUser,
        ILogger<VenuesController> logger)
    {
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/catalog/venues — tạo Venue.
    /// </summary>
    [RequirePermission("catalog.events.create")]
    [HttpPost("venues")]
    public async Task<ActionResult<ApiResponse<VenueDto>>> CreateVenue(
        [FromBody] CreateVenueRequest request,
        [FromServices] CreateVenueCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var venue = await handler.HandleAsync(new CreateVenueCommand(
            request.Name, request.Province, request.District, request.Ward, request.AddressDetail,
            userId.Value, organizationId.Value, request.ClientId), ct);
        return Ok(ApiResponse<VenueDto>.Ok(venue.ToDto(), "Venue created."));
    }

    /// <summary>
    /// PUT /api/catalog/venues/{id} — cập nhật Venue hiện có.
    /// Dùng khi organizer sửa thông tin địa điểm của sự kiện đã có venueId,
    /// giữ nguyên Id để sơ đồ ghế (map_sections theo CatalogVenueId) không mất.
    /// </summary>
    [RequirePermission("catalog.events.update")]
    [HttpPut("venues/{id:guid}")]
    public async Task<ActionResult<ApiResponse<VenueDto>>> UpdateVenue(
        Guid id,
        [FromBody] UpdateVenueRequest request,
        [FromServices] UpdateVenueCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var venue = await handler.HandleAsync(new UpdateVenueCommand(
            id, userId.Value, request.Name, request.Province, request.District, request.Ward, request.AddressDetail, organizationId.Value), ct);
        return Ok(ApiResponse<VenueDto>.Ok(venue.ToDto(), "Venue updated."));
    }

    /// <summary>
    /// GET /api/catalog/venues/{id} — chi tiết Venue.
    /// Public: venue name/address is needed by the public event-detail page
    /// (guest visitors), so it must be reachable without authentication.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("venues/{id:guid}")]
    public async Task<ActionResult<ApiResponse<VenueDto>>> GetVenue(
        Guid id,
        [FromServices] VenueQueries queries,
        CancellationToken ct)
    {
        var venue = await queries.GetVenueAsync(id, ct);
        return Ok(ApiResponse<VenueDto>.Ok(venue));
    }
}
