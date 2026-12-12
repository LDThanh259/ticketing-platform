using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Options;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Models.Paging;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;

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

    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.admin")]
    [HttpGet("events/admin")]
    public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetAdminEvents(
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct)
        => Ok(ApiResponse<List<EventDto>>.Ok(await queries.GetAdminEventsAsync(ct)));

    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.admin")]
    [HttpGet("events/admin/{id:guid}")]
    public async Task<ActionResult<ApiResponse<EventDto>>> GetAdminEvent(
        Guid id,
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct)
        => Ok(ApiResponse<EventDto>.Ok(await queries.GetAdminEventAsync(id, ct)));

    /// <summary>
    /// GET /api/catalog/categories — Public: danh mục đang bật (IsActive), sắp theo
    /// SortOrder. Menu public (header) render từ đây thay vì hard-code.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("categories")]
    public async Task<ActionResult<ApiResponse<List<PublicEventCategoryDto>>>> GetCategories(
        [FromServices] PublicEventQueries queries,
        CancellationToken ct)
        => Ok(ApiResponse<List<PublicEventCategoryDto>>.Ok(await queries.GetCategoriesAsync(ct)));

    /// <summary>
    /// GET /api/catalog/events — Public: chỉ trả Published/Completed.
    /// Hỗ trợ q/category/categories/from/to/featured/uncategorized/ongoing/sort/page/pageSize
    /// tại server (page≤100, page≥1). Khi uncategorized=true, category/categories
    /// bị bỏ qua.
    /// Ưu tiên sự kiện có suất đang diễn ra, trong nhóm này EndAt gần nhất đứng trước.
    /// lọc + đếm chạy trong DB, không trả toàn bộ danh sách.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("events")]
    public async Task<ActionResult<ApiResponse<PagedResult<PublicEventDto>>>> GetPublicEvents(
        [FromServices] PublicEventQueries queries,
        string? q = null,
        string? category = null,
        string? categories = null,
        string? categorySlug = null,
        DateTime? from = null,
        DateTime? to = null,
        bool featured = false,
        bool uncategorized = false,
        bool ongoing = false,
        string? sort = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await queries.SearchPublicEventsAsync(
            new PublicEventFilter
            {
                Q = q,
                CategorySlugs = ParseCategorySlugs(category, categories, categorySlug),
                Featured = featured,
                Uncategorized = uncategorized,
                Ongoing = ongoing,
                Sort = sort,
                From = from,
                To = to,
                Page = page,
                PageSize = pageSize
            }, ct);
        return Ok(ApiResponse<PagedResult<PublicEventDto>>.Ok(result));
    }

    private static IReadOnlyList<string> ParseCategorySlugs(
        string? category, string? categories, string? legacyCategorySlug)
    {
        var values = (categories ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (!string.IsNullOrWhiteSpace(category))
            values.Insert(0, category);
        if (values.Count == 0 && !string.IsNullOrWhiteSpace(legacyCategorySlug))
            values.Add(legacyCategorySlug);
        return values;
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
    /// GET /api/catalog/events/mine — Organizer: danh sách event của mình, lọc + phân trang ở server.
    /// </summary>
    /// <remarks>
    /// <para><b>status</b> — xem <c>OrganizerEventStatus</c>:
    /// <c>all</c> (mặc định, gồm cả cancelled) | <c>upcoming</c> (Published, chưa qua EndAt) |
    /// <c>past</c> (Completed, hoặc Published đã qua EndAt) | <c>pending</c> (PendingReview) |
    /// <c>draft</c> (Draft) | <c>cancelled</c> (Cancelled — riêng, KHÔNG gộp vào past).</para>
    /// <para>Mốc thời gian là UTC, ghim một lần cho cả request. Từ khóa <c>q</c> khớp tiêu đề,
    /// không phân biệt hoa thường. page ≥ 1, pageSize 1..100; lọc và đếm chạy trong DB.</para>
    /// </remarks>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.own")]
    [HttpGet("events/mine")]
    public async Task<ActionResult<ApiResponse<PagedResult<EventDto>>>> GetMyEvents(
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct,
        string? q = null,
        string? status = null,
        string? sort = null,
        int page = 1,
        int pageSize = 20)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        var result = await queries.SearchMyEventsAsync(new OrganizerEventFilter
        {
            Q = q,
            Status = status,
            Sort = sort,
            Page = page,
            PageSize = pageSize
        }, userId.Value, organizationId.Value, ct);
        return Ok(ApiResponse<PagedResult<EventDto>>.Ok(result));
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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        var eventDto = await queries.GetMyEventAsync(id, userId.Value, organizationId.Value, ct);
        return Ok(ApiResponse<EventDto>.Ok(eventDto));
    }

    /// <summary>Suất diễn tối thiểu để cấu hình cổng; chỉ Admission managers trong cùng org.</summary>
    [Authorize(Policy = "PrivilegedMfa")]
    [HttpGet("events/{id:guid}/admission-shows")]
    public async Task<IActionResult> GetAdmissionShows(
        Guid id,
        [FromServices] ICatalogRepository repository,
        [FromServices] IOrgPermissionEvaluator permissions,
        CancellationToken ct)
    {
        if (_currentUser.UserId is not Guid userId) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is not Guid orgId
            || !await permissions.HasPermissionAsync(userId, "admission.assignment.manage", orgId, ct))
            return Forbid();

        var eventAggregate = await repository.GetEventByIdAsync(id, ct);
        if (eventAggregate is null || eventAggregate.OrganizationId != orgId) return NotFound();

        return Ok(new
        {
            eventId = id,
            eventTitle = eventAggregate.Title,
            items = eventAggregate.Shows.Select(show => new
            {
                showId = show.Id,
                show.StartAt,
                show.EndAt,
                show.Status
            })
        });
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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var command = new CreateEventCommand(
            request.Title, request.Description, ResolveCategorySlugs(request.CategorySlugs, request.Category ?? request.CategorySlug),
            request.Mode, request.VenueId, request.BannerMediaId,
            request.BannerMobileMediaId, request.DeliveryMode, request.RefundPolicy,
            request.SupportContactName, request.SupportContactPhone, request.SeoKeywords,
            request.BankName, request.BankAccountNumber, request.BankAccountHolder, request.BankBranch,
            request.OrganizerName, request.OrganizerInfo, request.OrganizerLogoMediaId,
            userId.Value, request.StartAt, request.EndAt,
            OrganizationId: organizationId.Value, ClientId: request.ClientId, Currency: request.Currency,
            VenueSnapshot: request.VenueSnapshot);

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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var command = new UpdateEventCommand(
            id, request.Title, request.Description, ResolveCategorySlugs(request.CategorySlugs, request.Category ?? request.CategorySlug),
            request.Mode, request.VenueId, request.BannerMediaId,
            request.BannerMobileMediaId, request.DeliveryMode, request.RefundPolicy,
            request.SupportContactName, request.SupportContactPhone, request.SeoKeywords,
            request.BankName, request.BankAccountNumber, request.BankAccountHolder, request.BankBranch,
            request.OrganizerName, request.OrganizerInfo, request.OrganizerLogoMediaId,
            request.StartAt, request.EndAt, OrganizationId: organizationId.Value, Currency: request.Currency,
            VenueSnapshot: request.VenueSnapshot);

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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var eventAggregate = await handler.HandleAsync(new SubmitEventCommand(id, userId.Value, organizationId.Value), ct);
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

        var eventAggregate = await handler.HandleAsync(new ReviewEventCommand(id, request.Approve, request.Reason, request.ExpectedUpdatedAt, userId.Value, request.IsFeatured), ct);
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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var eventAggregate = await handler.HandleAsync(new CancelEventCommand(id, userId.Value, request.Reason, organizationId.Value), ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), "Event cancelled."));
    }

    private static IReadOnlyList<string> ResolveCategorySlugs(IReadOnlyList<string> slugs, string? legacyCategory)
        => slugs.Count > 0
            ? slugs
            : legacyCategory is null
                ? []
                : [CategoryCatalog.TryResolveSlug(legacyCategory, out var category) ? category.Slug : legacyCategory];
}
