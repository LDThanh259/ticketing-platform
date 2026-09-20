using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Options;
using Ticketing.Core.Models.Paging;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Identity;

namespace Ticketing.Catalog.Api.Controllers;

/// <summary>
/// Quản lý Event — Organizer CRUD + Public read.
/// </summary>
[ApiController]
[Route("api/catalog")]
public class EventsController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<EventsController> _logger;

    public EventsController(
        ICurrentUserContext currentUser,
        ILogger<EventsController> logger)
    {
        _currentUser = currentUser;
        _logger = logger;
    }

    // ==========================================
    // Public endpoints
    // ==========================================

    /// <summary>
    /// GET /api/catalog/events — Public: chỉ trả Published/Completed.
    /// Hỗ trợ q/category/from/to/page/pageSize tại server (page≤100, page≥1);
    /// lọc + đếm chạy trong DB, không trả toàn bộ danh sách.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("events")]
    public async Task<ActionResult<ApiResponse<PagedResult<PublicEventDto>>>> GetPublicEvents(
        [FromServices] PublicEventQueries queries,
        string? q = null,
        string? category = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await queries.SearchPublicEventsAsync(
            new PublicEventFilter { Q = q, Category = category, From = from, To = to, Page = page, PageSize = pageSize }, ct);
        return Ok(ApiResponse<PagedResult<PublicEventDto>>.Ok(result));
    }

    /// <summary>
    /// GET /api/catalog/events/{id} — Public: chỉ xem được nếu Published/Completed.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("events/{id:guid}")]
    public async Task<ActionResult<ApiResponse<PublicEventDto>>> GetPublicEvent(
        Guid id,
        [FromServices] PublicEventQueries queries,
        CancellationToken ct)
    {
        var eventDto = await queries.GetPublicEventAsync(id, ct);
        return Ok(ApiResponse<PublicEventDto>.Ok(eventDto));
    }

    // ==========================================
    // Organizer endpoints
    // ==========================================

    /// <summary>
    /// GET /api/catalog/events/mine — Organizer: trả tất cả Event của mình.
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.own")]
    [HttpGet("events/mine")]
    public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetMyEvents(
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var events = await queries.GetMyEventsAsync(userId.Value, ct);
        return Ok(ApiResponse<List<EventDto>>.Ok(events));
    }

    /// <summary>
    /// GET /api/catalog/events/mine/{id} — Organizer: xem Event của mình (mọi trạng thái).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.own")]
    [HttpGet("events/mine/{id:guid}")]
    public async Task<ActionResult<ApiResponse<EventDto>>> GetMyEvent(
        Guid id,
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var eventDto = await queries.GetMyEventAsync(id, userId.Value, ct);
        return Ok(ApiResponse<EventDto>.Ok(eventDto));
    }

    /// <summary>
    /// POST /api/catalog/events — Tạo Event (Draft), bắt buộc bannerMediaId.
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.create")]
    [HttpPost("events")]
    public async Task<ActionResult<ApiResponse<EventDto>>> CreateEvent(
        [FromBody] CreateEventRequest request,
        [FromServices] CreateEventCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var command = new CreateEventCommand(
            request.Title, request.Description, request.Category,
            request.Mode, request.VenueId, request.BannerMediaId,
            request.BannerMobileMediaId, request.DeliveryMode, request.RefundPolicy,
            request.SupportContactName, request.SupportContactPhone, request.SeoKeywords,
            request.BankName, request.BankAccountNumber, request.BankAccountHolder, request.BankBranch,
            request.OrganizerName, request.OrganizerInfo, request.OrganizerLogoMediaId,
            userId.Value, request.StartAt, request.EndAt);

        var eventAggregate = await handler.HandleAsync(command, ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), "Event created."));
    }

    /// <summary>
    /// PUT /api/catalog/events/{id} — Sửa thông tin Event (chỉ khi còn Draft).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [HttpPut("events/{id:guid}")]
    public async Task<ActionResult<ApiResponse<EventDto>>> UpdateEvent(
        Guid id,
        [FromBody] UpdateEventRequest request,
        [FromServices] UpdateEventCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var command = new UpdateEventCommand(
            id, request.Title, request.Description, request.Category,
            request.Mode, request.VenueId, request.BannerMediaId,
            request.BannerMobileMediaId, request.DeliveryMode, request.RefundPolicy,
            request.SupportContactName, request.SupportContactPhone, request.SeoKeywords,
            request.BankName, request.BankAccountNumber, request.BankAccountHolder, request.BankBranch,
            request.OrganizerName, request.OrganizerInfo, request.OrganizerLogoMediaId,
            request.StartAt, request.EndAt);

        var eventAggregate = await handler.HandleAsync(command, userId.Value, ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), "Event updated."));
    }

    /// <summary>
    /// POST /api/catalog/events/{id}/submit — Submit review (Draft → PendingReview → auto Published).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.publish")]
    [HttpPost("events/{id:guid}/submit")]
    public async Task<ActionResult<ApiResponse<EventDto>>> SubmitEvent(
        Guid id,
        [FromServices] SubmitEventCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var eventAggregate = await handler.HandleAsync(new SubmitEventCommand(id, userId.Value), ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), "Event submitted."));
    }

    [Authorize(Policy = "RequirePermission")]
    [Authorize(Policy = "PrivilegedMfa")]
    [RequirePermission("catalog.events.approve.global")]
    [HttpPost("events/{id:guid}/review")]
    public async Task<ActionResult<ApiResponse<EventDto>>> ReviewEvent(
        Guid id,
        [FromBody] ReviewEventRequest request,
        [FromServices] ReviewEventCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var eventAggregate = await handler.HandleAsync(new ReviewEventCommand(id, request.Approve, request.Reason, request.ExpectedUpdatedAt, userId.Value), ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), request.Approve ? "Event approved." : "Event rejected."));
    }

    /// <summary>
    /// POST /api/catalog/events/{id}/cancel — Hủy Event.
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.cancel")]
    [HttpPost("events/{id:guid}/cancel")]
    public async Task<ActionResult<ApiResponse<EventDto>>> CancelEvent(
        Guid id,
        [FromBody] CancelEventRequest request,
        [FromServices] CancelEventCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var eventAggregate = await handler.HandleAsync(new CancelEventCommand(id, userId.Value, request.Reason), ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), "Event cancelled."));
    }
}
