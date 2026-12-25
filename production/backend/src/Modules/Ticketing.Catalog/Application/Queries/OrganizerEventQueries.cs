using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Paging;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Queries;

/// <summary>
/// Tab trạng thái của danh sách Ban tổ chức. Mỗi giá trị ánh xạ đúng một vị trí trong
/// <see cref="Catalog.Domain.Enums.EventStatus"/>, cộng thời gian UTC khi tab cần nó.
/// </summary>
public static class OrganizerEventStatus
{
    public const string All = "all";
    public const string Upcoming = "upcoming";

    /// <summary>Published và chưa tới giờ bắt đầu — tab "Đang mở bán". Cùng với <see cref="Live"/> tạo thành <see cref="Upcoming"/>.</summary>
    public const string OnSale = "onsale";

    /// <summary>Published, đã bắt đầu và chưa kết thúc — tab "Đang diễn".</summary>
    public const string Live = "live";
    public const string Past = "past";
    public const string Pending = "pending";
    public const string Draft = "draft";

    /// <summary>
    /// Trạng thái riêng, KHÔNG gộp vào <see cref="Past"/>: một sự kiện đã hủy không phải
    /// "đã diễn ra xong". Trước đây UI map Cancelled → past, làm người tổ chức tưởng
    /// sự kiện đã tổ chức xong trong khi thực tế không diễn ra.
    /// </summary>
    public const string Cancelled = "cancelled";

    public static bool IsKnown(string? value) => value is null or ""
        || value is All or Upcoming or OnSale or Live or Past or Pending or Draft or Cancelled;
}

/// <summary>Bộ lọc + phân trang server-side cho GET /api/catalog/events/mine.</summary>
public sealed record OrganizerEventFilter
{
    /// <summary>Từ khóa tìm trong tiêu đề (không phân biệt hoa thường).</summary>
    public string? Q { get; init; }

    /// <summary>Một trong <see cref="OrganizerEventStatus"/>; null = <c>all</c>.</summary>
    public string? Status { get; init; }

    /// <summary>start_asc | start_desc | created_desc (mặc định) | title_asc.</summary>
    public string? Sort { get; init; }

    /// <summary>Chỉ lấy sự kiện có thời gian diễn giao với [From, To). Null = không giới hạn đầu đó.</summary>
    public DateTime? From { get; init; }

    /// <summary>Mốc cuối (không gồm) của khoảng thời gian; xem <see cref="From"/>.</summary>
    public DateTime? To { get; init; }

    /// <summary>Chỉ lấy sự kiện tổ chức tại địa điểm này.</summary>
    public Guid? VenueId { get; init; }

    /// <summary>
    /// Null: chỉ sự kiện do chính người gọi tạo (quy tắc cũ). Có giá trị: các sự kiện này trong
    /// tổ chức, theo mọi nguồn quyền (nhân sự sự kiện bật).
    /// </summary>
    public IReadOnlyCollection<Guid>? VisibleEventIds { get; init; }

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;

    /// <summary>
    /// Mốc thời gian UTC đã ghim cho cả request. Ghim một lần ở tầng Application để
    /// `upcoming`/`past` không đổi định nghĩa giữa lúc đếm và lúc lấy trang.
    /// </summary>
    public DateTime NowUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Số sự kiện mỗi tab của <see cref="OrganizerEventStatus"/>. Tính cùng phạm vi và cùng từ khóa
/// với danh sách nhưng không áp tab, nên các số luôn khớp với <c>totalCount</c> khi chuyển tab.
/// <c>All</c> = tổng các tab còn lại (mỗi sự kiện thuộc đúng một tab). <c>Upcoming</c> = <c>OnSale</c> + <c>Live</c>.
/// </summary>
public sealed record OrganizerEventFacets(int All, int Upcoming, int Past, int Pending, int Draft, int Cancelled, int OnSale, int Live);

/// <summary>Trang danh sách kèm facet (null khi client không yêu cầu <c>include=facets</c>).</summary>
public sealed record OrganizerEventPage : PagedResult<EventDto>
{
    public OrganizerEventPage(PagedResult<EventDto> page, OrganizerEventFacets? facets)
        : base(page.Items, page.TotalCount, page.PageNumber, page.PageSize) => Facets = facets;

    public OrganizerEventFacets? Facets { get; init; }
}

/// <summary>
/// Truy vấn cho Organizer: trả Event của chính mình (mọi trạng thái).
/// </summary>
public sealed class OrganizerEventQueries
{
    private readonly ICatalogRepository _repository;
    private readonly IDateTimeProvider _clock;
    private readonly EventScope _scope;

    public OrganizerEventQueries(ICatalogRepository repository, IDateTimeProvider clock, EventScope? scope = null)
    {
        _repository = repository;
        _clock = clock;
        _scope = scope ?? EventScope.Legacy(repository);
    }

    /// <summary>Giới hạn cứng bất kể client truyền gì — chống unbounded response.</summary>
    public const int MaxPageSize = 100;

    /// <summary>
    /// Danh sách có phân trang + lọc tại DB. Trả <see cref="PagedResult{T}"/> đúng
    /// convention của Catalog (xem <c>GET /api/catalog/events</c>).
    /// </summary>
    public async Task<PagedResult<EventDto>> SearchMyEventsAsync(
        OrganizerEventFilter filter, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var visible = await _scope.VisibleEventIdsAsync(organizerId, organizationId, ct);
        var page = await _repository.SearchOrganizerEventsAsync(filter with
        {
            VisibleEventIds = visible,
            Page = Math.Max(1, filter.Page),
            PageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize),
            Q = Normalize(filter.Q),
            Sort = Normalize(filter.Sort),
            // Tab không xác định = "tất cả" thay vì 400: đây là tham số điều hướng UI,
            // client cũ và client mới đều phải chạy được với cùng một endpoint.
            Status = OrganizerEventStatus.IsKnown(filter.Status) ? filter.Status : OrganizerEventStatus.All,
            NowUtc = _clock.UtcNow
        }, organizerId, organizationId, ct);
        return visible is null ? page : page with { Items = page.Items.Select(HidePayout).ToList() };
    }

    /// <summary>Danh sách + facet trạng thái. Facet chạy một truy vấn GROUP BY riêng trong DB.</summary>
    public async Task<OrganizerEventPage> SearchMyEventsWithFacetsAsync(
        OrganizerEventFilter filter, Guid organizerId, Guid organizationId, bool includeFacets, CancellationToken ct = default)
    {
        var page = await SearchMyEventsAsync(filter, organizerId, organizationId, ct);
        if (!includeFacets) return new OrganizerEventPage(page, null);
        var facets = await _repository.CountOrganizerEventFacetsAsync(filter with
        {
            VisibleEventIds = await _scope.VisibleEventIdsAsync(organizerId, organizationId, ct),
            Q = Normalize(filter.Q),
            NowUtc = _clock.UtcNow
        }, organizerId, organizationId, ct);
        return new OrganizerEventPage(page, facets);
    }

    /// <summary>Sự kiện của mình theo danh sách id (tối đa <see cref="MaxPageSize"/>); id lạ bị bỏ qua.</summary>
    public async Task<List<EventDto>> GetMyEventsByIdsAsync(
        IReadOnlyCollection<Guid> eventIds, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        if (eventIds.Count > MaxPageSize)
            throw new ValidationException(BusinessErrorCodes.ValidationError, $"At most {MaxPageSize} event ids per request.");
        var visible = await _scope.VisibleEventIdsAsync(organizerId, organizationId, ct);
        if (visible is null)
        {
            var own = await _repository.GetEventsForOrganizerByIdsAsync(eventIds, organizerId, organizationId, ct);
            return own.Select(e => e.ToDto()).ToList();
        }
        var allowed = eventIds.Where(visible.Contains).ToArray();
        var events = await _repository.GetEventsInOrganizationByIdsAsync(allowed, organizationId, ct);
        return events.Select(e => HidePayout(e.ToDto())).ToList();
    }

    public async Task<List<EventDto>> GetMyEventsAsync(Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        var visible = await _scope.VisibleEventIdsAsync(organizerId, organizationId, ct);
        if (visible is null)
            return (await _repository.GetEventsForOrganizerAsync(organizerId, organizationId, ct)).Select(e => e.ToDto()).ToList();
        var events = await _repository.GetEventsInOrganizationByIdsAsync(visible, organizationId, ct);
        return events.OrderByDescending(e => e.CreatedAt).Select(e => HidePayout(e.ToDto())).ToList();
    }

    public async Task<EventDto> GetMyEventAsync(Guid eventId, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        var (eventAggregate, _) = await _scope.LoadAsync(eventId, organizerId, organizationId, Ticketing.Core.Contracts.EventAccess.EventPermissions.Read, ct);
        return await ToOrganizerDtoAsync(eventAggregate, organizerId, ct);
    }

    /// <summary>
    /// DTO của sự kiện cho phía BTC: tài khoản nhận tiền chỉ trả cho người sửa được nó hoặc xem
    /// được tài chính. Mọi API trả sự kiện cho người có quyền cấp sự kiện (GET, PUT, submit, hủy)
    /// đi qua đây để không lộ tài khoản ở phản hồi ghi.
    /// </summary>
    public async Task<EventDto> ToOrganizerDtoAsync(Ticketing.Catalog.Domain.Entities.Event eventAggregate, Guid actorId, CancellationToken ct = default)
    {
        var dto = eventAggregate.ToDto();
        var seesPayout = await _scope.CanAsync(eventAggregate.Id, actorId, Ticketing.Core.Contracts.EventAccess.EventPermissions.PayoutUpdate, ct)
            || await _scope.CanAsync(eventAggregate.Id, actorId, Ticketing.Core.Contracts.EventAccess.EventPermissions.FinanceRead, ct);
        return seesPayout ? dto : HidePayout(dto);
    }

    /// <summary>Danh sách không cần tài khoản nhận tiền; flag bật thì luôn ẩn ở danh sách.</summary>
    private static EventDto HidePayout(EventDto dto) =>
        dto with { BankName = null, BankAccountNumber = null, BankAccountHolder = null, BankBranch = null };

    public async Task<List<EventDto>> GetAdminEventsAsync(CancellationToken ct = default)
    {
        var events = await _repository.GetAllEventsForAdminAsync(ct);
        return events.Select(e => e.ToDto()).ToList();
    }

    public async Task<EventDto> GetAdminEventAsync(Guid eventId, CancellationToken ct = default)
    {
        var eventAggregate = await _repository.GetEventByIdAsync(eventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventId} not found.");
        return eventAggregate.ToDto();
    }

    private static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
}