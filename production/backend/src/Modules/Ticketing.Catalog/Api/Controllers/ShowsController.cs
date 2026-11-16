using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Core.Money;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;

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
    private readonly ICatalogRepository _repository;
    private readonly ILogger<ShowsController> _logger;

    public ShowsController(
        ICurrentUserContext currentUser,
        ICatalogRepository repository,
        ILogger<ShowsController> logger)
    {
        _currentUser = currentUser;
        _repository = repository;
        _logger = logger;
    }

    // Price của hạng vé thuộc event, không thuộc show: mapper cần đơn vị đó. Handler đã
    // bảo đảm show tồn tại; null là dữ liệu hỏng nên trả currency legacy.
    private async Task<string> ResolveCurrencyAsync(Guid showId, CancellationToken ct) =>
        await _repository.GetEventCurrencyByShowIdAsync(showId, ct) ?? CurrencyCatalog.LegacyDefaultCode;

    /// <summary>GET /api/catalog/shows/{showId}/map — public show-scoped immutable map.</summary>
    [AllowAnonymous]
    [HttpGet("shows/{showId:guid}/map")]
    public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetPublicShowMap(
        Guid showId,
        [FromServices] PublicEventQueries queries,
        [FromServices] IMapVersionReader mapVersions,
        CancellationToken ct)
    {
        var map = await queries.GetPublicShowMapAsync(showId, mapVersions, ct);
        if (map is null)
        {
            return NotFound(ApiResponse<VenueMapDto>.Fail(
                BusinessErrorCodes.NotFound, "Show chưa có sơ đồ được gán."));
        }
        return Ok(ApiResponse<VenueMapDto>.Ok(map));
    }

    /// <summary>GET /api/catalog/shows/{showId}/legacy-map — explicit mutable legacy/unassigned compatibility path.</summary>
    [AllowAnonymous]
    [HttpGet("shows/{showId:guid}/legacy-map")]
    public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetPublicLegacyShowMap(
        Guid showId,
        [FromServices] PublicEventQueries queries,
        [FromServices] ILegacyShowMapReader venueMaps,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var map = await queries.GetPublicLegacyShowMapAsync(showId, venueMaps, ct);
        if (map is null)
        {
            return Problem(statusCode: 404, title: "Show map not found.");
        }
        return Ok(ApiResponse<VenueMapDto>.Ok(map));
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
        return Ok(ApiResponse<ShowDto>.Ok(show.ToDto(await ResolveCurrencyAsync(show.Id, ct)), "Show created."));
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
        return Ok(ApiResponse<ShowDto>.Ok(show.ToDto(await ResolveCurrencyAsync(show.Id, ct)), "Show cancelled."));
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
        return Ok(ApiResponse<ShowDto>.Ok(show.ToDto(await ResolveCurrencyAsync(show.Id, ct)), "Map version assigned."));
    }

    /// <summary>
    /// POST /api/catalog/shows/{showId}/configuration — Lưu cấu hình suất diễn nhất quán (Atomic Configuration Commit).
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [HttpPost("shows/{showId:guid}/configuration")]
    public async Task<ActionResult<ApiResponse<SaveShowConfigurationResponse>>> SaveConfiguration(
        Guid showId,
        [FromBody] SaveShowConfigurationRequest request,
        [FromServices] SaveShowConfigurationCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var expectedRevision = request.ExpectedShowRevision;
        if (Request.Headers.TryGetValue("If-Match", out var ifMatch)
            && int.TryParse(ifMatch.ToString().Trim('\"'), out var headerRev))
        {
            expectedRevision = headerRev;
        }

        var idempotencyKey = request.IdempotencyKey;
        if (Request.Headers.TryGetValue("X-Idempotency-Key", out var headerKey)
            && Guid.TryParse(headerKey.ToString(), out var parsedKey))
        {
            idempotencyKey = parsedKey;
        }

        var result = await handler.HandleAsync(
            new SaveShowConfigurationCommand(
                showId,
                expectedRevision,
                idempotencyKey,
                request.MapSnapshot,
                request.TicketAssignments,
                userId.Value,
                organizationId.Value), ct);

        return Ok(ApiResponse<SaveShowConfigurationResponse>.Ok(result, "Đã lưu cấu hình suất diễn thành công."));
    }

    /// <summary>
    /// PUT /api/catalog/shows/{showId} — Sửa thời gian bắt đầu/kết thúc suất diễn.
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [HttpPut("shows/{showId:guid}")]
    public async Task<ActionResult<ApiResponse<ShowDto>>> UpdateSchedule(
        Guid showId,
        [FromBody] UpdateShowScheduleRequest request,
        [FromServices] UpdateShowScheduleCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var result = await handler.HandleAsync(
            new UpdateShowScheduleCommand(showId, request.StartAt, request.EndAt, userId.Value, organizationId.Value), ct);

        return Ok(ApiResponse<ShowDto>.Ok(result, "Show schedule updated."));
    }

    /// <summary>
    /// DELETE /api/catalog/shows/{showId} — Xóa một suất diễn chưa phát sinh bán.
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [HttpDelete("shows/{showId:guid}")]
    public async Task<ActionResult<ApiResponse<object?>>> DeleteShow(
        Guid showId,
        [FromServices] DeleteShowCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        await handler.HandleAsync(new DeleteShowCommand(showId, userId.Value, organizationId.Value), ct);
        return Ok(ApiResponse<object?>.Ok(null, "Show deleted."));
    }

    /// <summary>
    /// GET /api/catalog/shows/{showId}/preview — Xem trước cấu hình suất diễn và kiểm tra sẵn sàng mở bán.
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [HttpGet("shows/{showId:guid}/preview")]
    public async Task<ActionResult<ApiResponse<ShowPreviewDto>>> GetPreview(
        Guid showId,
        [FromServices] EditorQueries queries,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var preview = await queries.GetShowPreviewAsync(
            new GetShowPreviewQuery(showId, userId.Value, organizationId.Value), ct);

        return Ok(ApiResponse<ShowPreviewDto>.Ok(preview));
    }
}
