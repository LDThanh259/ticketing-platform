using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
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
using Ticketing.Core.Exceptions;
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
    private readonly ShowMapService _showMapService;

    public ShowsController(
        ICurrentUserContext currentUser,
        ICatalogRepository repository,
        ShowMapService showMapService,
        ILogger<ShowsController> logger)
    {
        _currentUser = currentUser;
        _repository = repository;
        _showMapService = showMapService;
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
        [FromServices] ShowMapService showMaps,
        CancellationToken ct)
    {
        var map = await queries.GetPublicShowMapAsync(showId, showMaps, ct);
        if (map is null)
        {
            return NotFound(ApiResponse<VenueMapDto>.Fail(
                BusinessErrorCodes.NotFound, "Show chưa có sơ đồ được gán."));
        }
        return Ok(ApiResponse<VenueMapDto>.Ok(map));
    }

    /// <summary>
    /// POST /api/catalog/events/{eventId}/shows — tạo Show (chỉ khi Event còn Draft).
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [EventPermission(EventPermissions.ShowsManage)]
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
    [EventPermission(EventPermissions.ShowsManage, "showId", EventRouteKind.Show)]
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
    [EventPermission(EventPermissions.MapsEdit, "showId", EventRouteKind.Show)]
    [HttpPost("shows/{showId:guid}/map-version")]
    public async Task<ActionResult<ApiResponse<ShowDto>>> AssignMapVersion(
        Guid showId,
        [FromBody] AssignMapVersionRequest request,
        [FromServices] AssignMapVersionCommandHandler handler,
        CancellationToken ct)
    {
        if (_currentUser.UserId is not { } actorId) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not { } organizationId) return Forbid();

        var show = await handler.HandleAsync(new AssignMapVersionCommand(
            showId, actorId, request.MapVersionId, organizationId), ct);
        return Ok(ApiResponse<ShowDto>.Ok(
            show.ToDto(await ResolveCurrencyAsync(show.Id, ct)), "Show map assigned."));
    }

    public sealed record InitializeShowMapRequest(int ExpectedRevision);

    [RequirePermission("catalog.shows.manage")]
    [EventPermission(EventPermissions.MapsEdit, "showId", EventRouteKind.Show)]
    [HttpPost("shows/{showId:guid}/map/from-template")]
    public async Task<ActionResult<ApiResponse<ShowMapReadModel>>> InitializeShowMap(
        Guid showId, [FromBody] InitializeShowMapRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } actorId) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not { } organizationId) return Forbid();
        var map = await _showMapService.InitializeFromVenueTemplateAsync(
            showId, actorId, organizationId, ct, request.ExpectedRevision);
        return Ok(ApiResponse<ShowMapReadModel>.Ok(map, "Đã sao chép map mẫu vào suất diễn."));
    }

    /// <summary>
    /// POST /api/catalog/shows/{showId}/configuration — Lưu cấu hình suất diễn nhất quán (Atomic Configuration Commit).
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [EventPermission(EventPermissions.ShowsManage, "showId", EventRouteKind.Show)]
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
    [EventPermission(EventPermissions.ShowsManage, "showId", EventRouteKind.Show)]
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
    [EventPermission(EventPermissions.ShowsManage, "showId", EventRouteKind.Show)]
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

    /// <summary>GET /api/catalog/shows/{showId}/map/edit — organizer map editor read.</summary>
    [RequirePermission("catalog.shows.manage")]
    [EventPermission(EventPermissions.MapsEdit, "showId", EventRouteKind.Show)]
    [HttpGet("shows/{showId:guid}/map/edit")]
    public async Task<ActionResult<ApiResponse<ShowMapReadModel>>> GetEditableShowMap(
        Guid showId, CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        var aggregate = await _repository.GetEventByShowIdAsync(showId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, "Show not found.");
        await HttpContext.RequestServices.GetRequiredService<Ticketing.Catalog.Application.EventScope>()
            .EnsureAsync(aggregate, userId.Value, organizationId.Value, EventPermissions.MapsEdit, ct);
        var map = await _showMapService.GetAsync(showId, ct);
        return map is null
            ? NotFound(ApiResponse<ShowMapReadModel>.Fail(BusinessErrorCodes.NotFound, "Show chưa có map riêng."))
            : Ok(ApiResponse<ShowMapReadModel>.Ok(map));
    }

    public sealed record SaveShowMapRequest(int ExpectedRevision, VenueMapDto Snapshot);

    /// <summary>PUT /api/catalog/shows/{showId}/map — save a show-owned map under optimistic concurrency.</summary>
    [RequirePermission("catalog.shows.manage")]
    [EventPermission(EventPermissions.MapsEdit, "showId", EventRouteKind.Show)]
    [HttpPut("shows/{showId:guid}/map")]
    public async Task<ActionResult<ApiResponse<ShowMapReadModel>>> SaveShowMap(
        Guid showId, [FromBody] SaveShowMapRequest request, CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        var map = await _showMapService.SaveAsync(
            showId, request.ExpectedRevision, request.Snapshot, userId.Value, organizationId.Value, ct);
        return Ok(ApiResponse<ShowMapReadModel>.Ok(map, "Show map saved."));
    }

    /// <summary>
    /// GET /api/catalog/shows/{showId}/preview — Xem trước cấu hình suất diễn và kiểm tra sẵn sàng mở bán.
    /// </summary>
    [RequirePermission("catalog.shows.manage")]
    [EventPermission(EventPermissions.Read, "showId", EventRouteKind.Show)]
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
