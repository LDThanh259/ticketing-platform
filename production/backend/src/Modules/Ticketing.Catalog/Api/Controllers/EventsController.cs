using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Infrastructure.Caching;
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
        [FromServices] ICacheStore? cache = null,
        CancellationToken ct = default)
    {
        var filter = new PublicEventFilter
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
        };

        // Trang chủ bắn ~10 truy vấn danh sách cho mỗi lượt xem và mọi khách nhận cùng một kết
        // quả: giữ kết quả vài giây trong ICacheStore (Redis ở production — dùng chung giữa các
        // instance API; Redis lỗi thì store tự đọc thẳng DB) để lượt truy cập đồng thời dùng
        // chung một lần đọc DB. Truy vấn có từ khoá tìm kiếm không cache — khoá do người dùng gõ
        // là không giới hạn.
        var result = cache is null || !string.IsNullOrWhiteSpace(q)
            ? await queries.SearchPublicEventsAsync(filter, ct)
            : await cache.GetOrCreateAsync(
                PublicListCacheKey(filter),
                async token => (await queries.SearchPublicEventsAsync(filter, token), new CacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = PublicListCacheDuration,
                }),
                ct);

        // Cho trình duyệt dùng lại khi quay lại trang (back/forward) trong thời gian ngắn.
        // "private": không cho proxy/CDN dùng chung response của API.
        Response.Headers.CacheControl = $"private, max-age={(int)PublicListBrowserCacheDuration.TotalSeconds}";
        return Ok(ApiResponse<PagedResult<PublicEventDto>>.Ok(result));
    }

    internal static readonly TimeSpan PublicListCacheDuration = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan PublicListBrowserCacheDuration = TimeSpan.FromSeconds(15);

    internal static string PublicListCacheKey(PublicEventFilter filter)
        => string.Join('|',
            "catalog:public-events:v1",
            string.Join(',', filter.CategorySlugs.Select(slug => slug.Trim().ToLowerInvariant()).Order(StringComparer.Ordinal)),
            filter.Featured ? "f" : "-",
            filter.Uncategorized ? "u" : "-",
            filter.Ongoing ? "o" : "-",
            filter.Sort?.Trim().ToLowerInvariant() ?? "-",
            filter.From?.ToUniversalTime().ToString("O") ?? "-",
            filter.To?.ToUniversalTime().ToString("O") ?? "-",
            Math.Max(1, filter.Page),
            Math.Clamp(filter.PageSize, 1, PublicEventQueries.MaxPageSize));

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
    /// <c>draft</c> (Draft) | <c>cancelled</c> (Cancelled — riêng, KHÔNG gộp vào past) |
    /// <c>onsale</c> (Published, chưa bắt đầu) | <c>live</c> (Published, đang diễn).</para>
    /// <para><b>from</b>/<b>to</b> (UTC, to không gồm) giữ sự kiện có thời gian diễn giao với khoảng đó;
    /// <b>venueId</b> giữ sự kiện tại địa điểm đó. Facet tính trên cùng phạm vi.</para>
    /// <para>Mốc thời gian là UTC, ghim một lần cho cả request. Từ khóa <c>q</c> khớp tiêu đề,
    /// không phân biệt hoa thường. page ≥ 1, pageSize 1..100; lọc và đếm chạy trong DB.</para>
    /// </remarks>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.own")]
    [EventPermission(EventPermissions.Read, "")]
    [HttpGet("events/mine")]
    public async Task<ActionResult<ApiResponse<OrganizerEventPage>>> GetMyEvents(
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct,
        string? q = null,
        string? status = null,
        string? sort = null,
        int page = 1,
        int pageSize = 20,
        string? include = null,
        DateTime? from = null,
        DateTime? to = null,
        Guid? venueId = null)
    {
        if (from is { } start && to is { } end && end <= start) return BadRequest();
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();
        // include=facets: thêm số đếm mỗi tab. Tách khỏi mặc định để caller cũ (vòng lặp đọc mọi
        // trang ở báo cáo) không trả thêm một truy vấn GROUP BY mỗi trang.
        var includeFacets = include?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains("facets", StringComparer.OrdinalIgnoreCase) == true;
        var result = await queries.SearchMyEventsWithFacetsAsync(new OrganizerEventFilter
        {
            Q = q,
            Status = status,
            Sort = sort,
            Page = page,
            PageSize = pageSize,
            From = from?.ToUniversalTime(),
            To = to?.ToUniversalTime(),
            VenueId = venueId
        }, userId.Value, organizationId.Value, includeFacets, ct);
        return Ok(ApiResponse<OrganizerEventPage>.Ok(result));
    }

    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.admin")]
    [HttpGet("imports/dashboard")]
    public async Task<ActionResult<ApiResponse<ImportDashboard>>> GetImportDashboard(
        [FromQuery] string? datasetId, [FromQuery] string? search, [FromQuery] string? status,
        [FromServices] ImportDashboardQuery query, CancellationToken ct, [FromQuery] int page = 1)
    {
        if (_currentUser.UserId is null) return Unauthorized();
        if (page < 1 || datasetId?.Length > 100 || search?.Length > 300 ||
            status is not (null or "partial" or "complete" or "unverified" or "published" or "pending"))
            return BadRequest();
        return Ok(ApiResponse<ImportDashboard>.Ok(await query.ReadAsync(datasetId, search, status, page, ct)));
    }

    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.admin")]
    [HttpGet("imports/inventory")]
    public async Task<ActionResult<ApiResponse<ImportInventoryReport>>> AuditInventory(
        [FromQuery] Guid? eventId, [FromQuery] Guid? after,
        [FromServices] ImportInventoryQuery query, CancellationToken ct)
    {
        if (_currentUser.UserId is null) return Unauthorized();
        if (eventId.HasValue && after.HasValue) return BadRequest();
        if (!query.IsAvailable) return StatusCode(503);
        var report = await query.ReadAsync(eventId, after, ct);
        if (eventId.HasValue && report.Rows.Count == 0) return NotFound();
        return Ok(ApiResponse<ImportInventoryReport>.Ok(report));
    }

    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.admin")]
    [HttpPost("imports/sources/lookup")]
    public async Task<ActionResult<ApiResponse<List<string>>>> LookupTicketboxSources(
        [FromBody] string[] ids, [FromServices] ImportSourcesService imports, CancellationToken ct)
    {
        if (_currentUser.UserId is null) return Unauthorized();
        return Ok(ApiResponse<List<string>>.Ok(await imports.LookupAsync(ids, ct)));
    }

    /// <summary>Confirm the actor and organization used by CreateEvent before uploading media.</summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.create")]
    [HttpGet("imports/context")]
    public IActionResult GetImportContext()
    {
        if (_currentUser.UserId is not { } userId) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not { } organizationId) return Forbid();
        return Ok(ApiResponse<object>.Ok(new { userId, organizationId }));
    }

    /// <summary>Lookup source provenance within the authenticated organization for import resume.</summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.own")]
    [HttpGet("events/by-source")]
    public async Task<ActionResult<ApiResponse<ImportSourceState>>> GetEventBySource(
        [FromQuery] string provider,
        [FromQuery] string sourceId,
        [FromServices] ImportSourcesService imports,
        CancellationToken ct)
    {
        if (_currentUser.UserId is null) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not { } organizationId) return Forbid();
        var result = await imports.GetAsync(provider, sourceId, organizationId, _currentUser.UserId.Value, ct);
        return result is null ? NotFound() : Ok(ApiResponse<ImportSourceState>.Ok(result));
    }

    /// <summary>Verify the persisted event graph and finalize provenance. Does not publish or provision inventory.</summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [HttpPost("events/{id:guid}/source/complete")]
    public async Task<ActionResult<ApiResponse<ImportSourceState>>> CompleteEventSource(
        Guid id,
        [FromBody] CompleteEventSourceRequest request,
        [FromServices] ImportSourcesService imports,
        CancellationToken ct)
    {
        if (_currentUser.UserId is null) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not { } organizationId) return Forbid();
        var result = await imports.CompleteAsync(
            request.Provider, request.SourceId, id, organizationId, _currentUser.UserId.Value, ct);
        return Ok(ApiResponse<ImportSourceState>.Ok(result, "Import graph verified. Inventory is not verified."));
    }

    /// <summary>
    /// GET /api/catalog/events/mine/{id} — Organizer: xem Event của mình (mọi trạng thái).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.read.own")]
    [EventPermission(EventPermissions.Read, "id")]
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
            timeZone = eventAggregate.TimeZone,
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

        if (HttpContext.Features.Get<TicketboxImportOwner>() is not null &&
            request.ExternalSource?.Provider != "ticketbox.vn") return Forbid();

        var command = new CreateEventCommand(
            request.Title, request.Description, ResolveCategorySlugs(request.CategorySlugs, request.Category ?? request.CategorySlug),
            request.Mode, request.VenueId, request.BannerMediaId,
            request.BannerMobileMediaId, request.DeliveryMode, request.RefundPolicy,
            request.SupportContactName, request.SupportContactPhone, request.SeoKeywords,
            request.BankName, request.BankAccountNumber, request.BankAccountHolder, request.BankBranch,
            request.OrganizerName, request.OrganizerInfo, request.OrganizerLogoMediaId,
            userId.Value, request.StartAt, request.EndAt,
            OrganizationId: organizationId.Value, ClientId: request.ClientId, Currency: request.Currency,
            VenueSnapshot: request.VenueSnapshot, TimeZone: request.TimeZone,
            ExternalSource: request.ExternalSource is { } source
                ? new ExternalEventSourceRegistration(source.Provider, source.SourceId, source.DatasetId,
                    source.PayloadSha256, source.SourceUrl, source.SourcePayload, source.ResolvedPayload,
                    source.EntityManifest)
                : null);

        var eventAggregate = await handler.HandleAsync(command, ct);
        return Ok(ApiResponse<EventDto>.Ok(eventAggregate.ToDto(), "Event created."));
    }

    /// <summary>
    /// PUT /api/catalog/events/{id} — Sửa thông tin Event (chỉ khi còn Draft).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [EventPermission(EventPermissions.Update, "id")]
    [HttpPut("events/{id:guid}")]
    public async Task<ActionResult<ApiResponse<EventDto>>> UpdateEvent(
        Guid id,
        [FromBody] UpdateEventRequest request,
        [FromServices] UpdateEventCommandHandler handler,
        [FromServices] OrganizerEventQueries queries,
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
            VenueSnapshot: request.VenueSnapshot, TimeZone: request.TimeZone);

        var eventAggregate = await handler.HandleAsync(command, userId.Value, ct);
        return Ok(ApiResponse<EventDto>.Ok(await queries.ToOrganizerDtoAsync(eventAggregate, userId.Value, ct), "Event updated."));
    }

    /// <summary>
    /// POST /api/catalog/events/{id}/submit — Submit review (Draft → PendingReview → auto Published).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.publish")]
    [EventPermission(EventPermissions.Submit, "id")]
    [HttpPost("events/{id:guid}/submit")]
    public async Task<ActionResult<ApiResponse<EventDto>>> SubmitEvent(
        Guid id,
        [FromServices] SubmitEventCommandHandler handler,
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var eventAggregate = await handler.HandleAsync(new SubmitEventCommand(id, userId.Value, organizationId.Value), ct);
        return Ok(ApiResponse<EventDto>.Ok(await queries.ToOrganizerDtoAsync(eventAggregate, userId.Value, ct), "Event submitted."));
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
    /// PUT /api/catalog/events/{eventId}/payout — Sửa tài khoản nhận tiền (chỉ khi còn Draft).
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.update")]
    [EventPermission(EventPermissions.PayoutUpdate)]
    [HttpPut("events/{eventId:guid}/payout")]
    public async Task<ActionResult<ApiResponse<EventDto>>> UpdateEventPayout(
        Guid eventId,
        [FromBody] UpdateEventPayoutRequest request,
        [FromServices] UpdateEventPayoutCommandHandler handler,
        CancellationToken ct)
    {
        if (_currentUser.UserId is not Guid userId) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not Guid organizationId) return Forbid();
        var updated = await handler.HandleAsync(new UpdateEventPayoutCommand(
            eventId, userId, organizationId,
            request.BankName, request.BankAccountNumber, request.BankAccountHolder, request.BankBranch), ct);
        return Ok(ApiResponse<EventDto>.Ok(updated.ToDto(), "Payout account updated."));
    }

    /// <summary>
    /// POST /api/catalog/events/{id}/cancel — Hủy Event.
    /// </summary>
    [Authorize(Policy = "RequirePermission")]
    [RequirePermission("catalog.events.cancel")]
    [EventPermission(EventPermissions.Cancel, "id")]
    [HttpPost("events/{id:guid}/cancel")]
    public async Task<ActionResult<ApiResponse<EventDto>>> CancelEvent(
        Guid id,
        [FromBody] CancelEventRequest request,
        [FromServices] CancelEventCommandHandler handler,
        [FromServices] OrganizerEventQueries queries,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var expected = request.ExpectedUpdatedAt;
        var ifMatch = Request.Headers.IfMatch.ToString().Trim().Trim('"');
        if (expected is null && ifMatch.Length > 0)
        {
            if (!DateTime.TryParse(ifMatch, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                return BadRequest();
            expected = parsed;
        }

        var eventAggregate = await handler.HandleAsync(new CancelEventCommand(
            id, userId.Value, request.Reason, organizationId.Value, expected, request.NotifyBuyers), ct);
        return Ok(ApiResponse<EventDto>.Ok(await queries.ToOrganizerDtoAsync(eventAggregate, userId.Value, ct), "Event cancelled."));
    }

    private static IReadOnlyList<string> ResolveCategorySlugs(IReadOnlyList<string> slugs, string? legacyCategory)
        => slugs.Count > 0
            ? slugs
            : legacyCategory is null
                ? []
                : [CategoryCatalog.TryResolveSlug(legacyCategory, out var category) ? category.Slug : legacyCategory];
}
