using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Exceptions;
using Xunit;

namespace Ticketing.OrganizerCenter.Tests;

/// <summary>
/// <c>GET /api/catalog/events/mine</c> — lọc + đếm + phân trang ở server.
///
/// <para>Đây là hợp đồng của màn hình danh sách Ban tổ chức. Trước đây endpoint trả về một
/// mảng phẳng và client tự lọc; mọi test dưới đây bảo vệ ba điều: (1) tab nghĩa đúng, kể cả
/// <c>cancelled</c> không bị gộp vào <c>past</c>; (2) <c>totalCount</c> khớp với tập hàng
/// trả về; (3) không rò sự kiện của tổ chức khác.</para>
/// </summary>
public sealed class OrganizerEventSearchTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherOrganizer = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid OtherOrganization = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    /// <summary>"Hôm nay" của bộ test. Cố định để ngữ nghĩa tab là hằng số.</summary>
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    // ============================================================
    // Ngữ nghĩa tab
    // ============================================================

    [Fact]
    public async Task Upcoming_ChỉLấyPublishedChưaKếtThúc()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Sắp tới", EventStatus.Published, Now.AddDays(10));
        Seed(db, "Vừa xong", EventStatus.Published, Now.AddDays(-1));
        Seed(db, "Nháp tương lai", EventStatus.Draft, Now.AddDays(30));
        Seed(db, "Chờ duyệt tương lai", EventStatus.PendingReview, Now.AddDays(30));

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.Upcoming, NowUtc = Now },
            Organizer, Organization);

        Assert.Equal(1, page.TotalCount);
        Assert.Equal("Sắp tới", page.Items[0].Title);
    }

    [Fact]
    public async Task Past_GộpCompletedVàPublishedĐãQua()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Đã diễn ra", EventStatus.Published, Now.AddDays(-2));
        Seed(db, "Đã hoàn tất", EventStatus.Completed, Now.AddDays(-2));
        Seed(db, "Còn lên", EventStatus.Published, Now.AddDays(2));

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.Past, NowUtc = Now },
            Organizer, Organization);

        Assert.Equal(2, page.TotalCount);
    }

    [Fact]
    public async Task Cancelled_KhongBịGộpVaoPast_DoDayTabRiengTonTai()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Hủy vì mưa", EventStatus.Cancelled, Now.AddDays(-3));

        var past = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.Past, NowUtc = Now },
            Organizer, Organization);
        var cancelled = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.Cancelled, NowUtc = Now },
            Organizer, Organization);
        var all = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.All, NowUtc = Now },
            Organizer, Organization);

        Assert.Empty(past.Items);
        Assert.Equal(1, cancelled.TotalCount);
        // `all` vẫn phải chứa cả sự kiện đã hủy — bỏ khỏi `all` sẽ làm nó biến mất khỏi UI.
        Assert.Equal(1, all.TotalCount);
    }

    [Fact]
    public async Task Draft_Pending_MỗiTabKhớpĐúngMộtTrạngThái()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Nháp", EventStatus.Draft, Now.AddDays(5));
        Seed(db, "Chờ", EventStatus.PendingReview, Now.AddDays(5));

        var draft = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.Draft, NowUtc = Now },
            Organizer, Organization);
        var pending = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = OrganizerEventStatus.Pending, NowUtc = Now },
            Organizer, Organization);

        Assert.Equal("Nháp", Assert.Single(draft.Items).Title);
        Assert.Equal("Chờ", Assert.Single(pending.Items).Title);
    }

    [Fact]
    public async Task TabKhongXacDinh_RoiVeAll_ThayViLoi()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "A", EventStatus.Draft, Now);
        Seed(db, "B", EventStatus.Published, Now);

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = "khong-ton-tai", NowUtc = Now },
            Organizer, Organization);

        Assert.Equal(2, page.TotalCount);
    }

    // ============================================================
    // Tìm kiếm
    // ============================================================

    [Fact]
    public async Task Q_LọcTheoTiêuĐềKhôngPhânBiệtHoaThuong()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Đêm Nhạc Acoustic", EventStatus.Published, Now.AddDays(1));
        Seed(db, "Hội chẩy Bệnh viện", EventStatus.Published, Now.AddDays(1));

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Q = "acoustic", NowUtc = Now },
            Organizer, Organization);

        Assert.Equal("Đêm Nhạc Acoustic", Assert.Single(page.Items).Title);
    }

    // ============================================================
    // Phân trang — tiêu chí "không tải toàn bộ danh sách về client"
    // ============================================================

    [Fact]
    public async Task PhanTrang_ChiaDongKhongLapLaiVaTotalCountLaTongSoThat()
    {
        using var holder = NewDb();
        var db = holder.Context;
        for (var i = 0; i < 7; i++) Seed(db, $"Sự kiện {i}", EventStatus.Published, Now.AddDays(i + 1));

        var p1 = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Page = 1, PageSize = 3, Sort = "start_asc", NowUtc = Now },
            Organizer, Organization);
        var p2 = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Page = 2, PageSize = 3, Sort = "start_asc", NowUtc = Now },
            Organizer, Organization);
        var p3 = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Page = 3, PageSize = 3, Sort = "start_asc", NowUtc = Now },
            Organizer, Organization);

        Assert.Equal(7, p1.TotalCount);
        Assert.Equal(3, p1.TotalPages);
        Assert.True(p1.HasNext && !p1.HasPrevious);
        Assert.True(p2.HasNext && p2.HasPrevious);
        Assert.False(p3.HasNext && p3.HasPrevious);

        var seen = p1.Items.Concat(p2.Items).Concat(p3.Items).Select(e => e.Id).ToList();
        Assert.Equal(7, seen.Distinct().Count());
    }

    [Fact]
    public async Task TrangVượtQuaCuối_RỗngNhưngTotalCountKhôngSai()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Sự kiện", EventStatus.Published, Now.AddDays(1));

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Page = 9, PageSize = 20, NowUtc = Now },
            Organizer, Organization);

        Assert.Empty(page.Items);
        Assert.Equal(1, page.TotalCount);
    }

    [Theory]
    [InlineData(0, 20, 1, 20)]
    [InlineData(-5, 20, 1, 20)]
    [InlineData(1, 0, 1, 1)]
    [InlineData(1, 5000, 1, OrganizerEventQueries.MaxPageSize)]
    public async Task ThamSoSaiLệchDuocKiemSoatLai_ClientKhongTheEpUnboundedResponse(
        int page, int pageSize, int expectedPage, int expectedSize)
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Sự kiện", EventStatus.Published, Now.AddDays(1));

        var result = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Page = page, PageSize = pageSize, NowUtc = Now },
            Organizer, Organization);

        Assert.Equal(expectedPage, result.PageNumber);
        Assert.Equal(expectedSize, result.PageSize);
    }

    // ============================================================
    // Scope sở hữu / tổ chức
    // ============================================================

    [Fact]
    public async Task DanhSach_ChiThaySuKienCuaDungOrganizerVaDungToChuc()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Của tôi", EventStatus.Published, Now.AddDays(1), Organizer, Organization);
        Seed(db, "Của người khác", EventStatus.Published, Now.AddDays(1), OtherOrganizer, Organization);
        Seed(db, "Cùng organizer, tổ chức khác", EventStatus.Published, Now.AddDays(1), Organizer, OtherOrganization);

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { NowUtc = Now }, Organizer, Organization);

        Assert.Equal("Của tôi", Assert.Single(page.Items).Title);
    }

    [Fact]
    public async Task KhongCoToChuc_ApiNemForbiddenKhongPhaiTraRong()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Sự kiện", EventStatus.Published, Now.AddDays(1));

        await Assert.ThrowsAsync<ForbiddenException>(() => Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { NowUtc = Now }, Organizer, Guid.Empty));
    }

    [Fact]
    public async Task GetMyEvent_SuKienCuaNguoiKhac_Answer404KhongPhai403()
    {
        using var holder = NewDb();
        var db = holder.Context;
        var theirs = Seed(db, "Của người khác", EventStatus.Published, Now.AddDays(1), OtherOrganizer, Organization);

        // 404 chứ không phải 403: 403 đã xác nhận "sự kiện này tồn tại nhưng anh không được
        // xem", tức là rò ra dữ liệu về tổ chức khác. Đây là cơ sở của mọi endpoint
        // /api/catalog/events/mine/{eventId}/...
        await Assert.ThrowsAsync<NotFoundException>(() => Queries(db).GetMyEventAsync(
            theirs, Organizer, Organization));

        // Chủ sự kiện của mình vẫn đọc được — chứng minh 404 là do scope, không phải do seed hỏng.
        var mine = Seed(db, "Của tôi", EventStatus.Published, Now.AddDays(1));
        Assert.Equal("Của tôi", (await Queries(db).GetMyEventAsync(mine, Organizer, Organization)).Title);
    }

    // ============================================================
    // Sắp xếp
    // ============================================================

    [Fact]
    public async Task SortTheoTen_HoatDinhVaTienDichIdLamThangLung()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "B", EventStatus.Published, Now.AddDays(3));
        Seed(db, "A", EventStatus.Published, Now.AddDays(1));
        Seed(db, "A", EventStatus.Published, Now.AddDays(2));

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Sort = "title_asc", NowUtc = Now },
            Organizer, Organization);

        Assert.Equal(["A", "A", "B"], page.Items.Select(e => e.Title));
        // Hai dòng "A" trùng tiêu đề phải có thứ tự ổn định giữa các lần gọi.
        var again = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Sort = "title_asc", NowUtc = Now },
            Organizer, Organization);
        Assert.Equal(page.Items.Select(e => e.Id), again.Items.Select(e => e.Id));
    }

    // ============================================================
    // Helpers
    // ============================================================

    private static TestDb<CatalogDbContext> NewDb() => new();

    // ============================================================
    // Facet đếm theo tab
    // ============================================================

    [Fact]
    public async Task Facets_DemMoiTabTheoCungNghia_BoQuaStatusNhungGiuTuKhoa()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Hòa nhạc sắp tới", EventStatus.Published, Now.AddDays(10));
        Seed(db, "Hòa nhạc đã qua", EventStatus.Published, Now.AddDays(-2));
        Seed(db, "Hòa nhạc hoàn tất", EventStatus.Completed, Now.AddDays(-2));
        Seed(db, "Hòa nhạc chờ duyệt", EventStatus.PendingReview, Now.AddDays(30));
        Seed(db, "Hòa nhạc nháp", EventStatus.Draft, Now.AddDays(30));
        Seed(db, "Hòa nhạc hủy", EventStatus.Cancelled, Now.AddDays(5));
        Seed(db, "Kịch nháp", EventStatus.Draft, Now.AddDays(30));
        Seed(db, "Hòa nhạc tổ chức khác", EventStatus.Published, Now.AddDays(10), organizationId: OtherOrganization);

        var page = await Queries(db).SearchMyEventsWithFacetsAsync(
            new OrganizerEventFilter { Q = "hòa nhạc", Status = OrganizerEventStatus.Draft, NowUtc = Now },
            Organizer, Organization, includeFacets: true);

        Assert.Equal(1, page.TotalCount);
        Assert.Equal(new OrganizerEventFacets(All: 6, Upcoming: 1, Past: 2, Pending: 1, Draft: 1, Cancelled: 1, OnSale: 1, Live: 0), page.Facets);

        var withoutFacets = await Queries(db).SearchMyEventsWithFacetsAsync(
            new OrganizerEventFilter(), Organizer, Organization, includeFacets: false);
        Assert.Null(withoutFacets.Facets);
        Assert.Equal(7, withoutFacets.TotalCount);
    }

    [Fact]
    public async Task OnSaleVaLive_TachUpcomingTheoGioBatDau()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Mở bán", EventStatus.Published, Now.AddDays(3));
        Seed(db, "Đang diễn", EventStatus.Published, Now.AddHours(-1));
        Seed(db, "Đã qua", EventStatus.Published, Now.AddDays(-2));
        Seed(db, "Nháp", EventStatus.Draft, Now.AddHours(-1));

        async Task<IReadOnlyList<string>> Titles(string status) => (await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { Status = status, NowUtc = Now }, Organizer, Organization)).Items.Select(e => e.Title).ToList();

        Assert.Equal(["Mở bán"], await Titles(OrganizerEventStatus.OnSale));
        Assert.Equal(["Đang diễn"], await Titles(OrganizerEventStatus.Live));
        Assert.Equal(2, (await Titles(OrganizerEventStatus.Upcoming)).Count);

        var page = await Queries(db).SearchMyEventsWithFacetsAsync(
            new OrganizerEventFilter { NowUtc = Now }, Organizer, Organization, includeFacets: true);
        Assert.Equal(1, page.Facets!.OnSale);
        Assert.Equal(1, page.Facets.Live);
        Assert.Equal(2, page.Facets.Upcoming);
    }

    [Fact]
    public async Task KhoangThoiGian_GiuSuKienCoThoiGianDienGiaoVoiKhoang_VaFacetCungPhamVi()
    {
        using var holder = NewDb();
        var db = holder.Context;
        Seed(db, "Tuần này", EventStatus.Published, Now.AddDays(2));
        Seed(db, "Tháng sau", EventStatus.Published, Now.AddDays(40));
        Seed(db, "Đang diễn", EventStatus.Published, Now.AddHours(-1));

        var page = await Queries(db).SearchMyEventsWithFacetsAsync(
            new OrganizerEventFilter { From = Now, To = Now.AddDays(7), NowUtc = Now },
            Organizer, Organization, includeFacets: true);

        Assert.Equal(["Đang diễn", "Tuần này"], page.Items.Select(e => e.Title).Order().ToList());
        Assert.Equal(2, page.Facets!.All);
    }

    [Fact]
    public async Task DiaDiem_ChiGiuSuKienTaiDiaDiemDo()
    {
        using var holder = NewDb();
        var db = holder.Context;
        var venue = Guid.NewGuid();
        Seed(db, "Ở nhà hát", EventStatus.Published, Now.AddDays(2), venueId: venue);
        Seed(db, "Trực tuyến", EventStatus.Published, Now.AddDays(2));

        var page = await Queries(db).SearchMyEventsAsync(
            new OrganizerEventFilter { VenueId = venue, NowUtc = Now }, Organizer, Organization);

        Assert.Equal("Ở nhà hát", Assert.Single(page.Items).Title);
    }

    [Fact]
    public async Task TheoDanhSachId_ChiTraSuKienCuaMinh_KemSuatVaHangVe()
    {
        using var holder = NewDb();
        var db = holder.Context;
        var mine = Seed(db, "Của mình", EventStatus.Published, Now.AddDays(10));
        var otherOrg = Seed(db, "Tổ chức khác", EventStatus.Published, Now.AddDays(10), organizationId: OtherOrganization);
        var otherOrganizer = Seed(db, "Người khác", EventStatus.Published, Now.AddDays(10), organizerId: OtherOrganizer);

        var events = await Queries(db).GetMyEventsByIdsAsync(
            [mine, otherOrg, otherOrganizer, Guid.NewGuid()], Organizer, Organization);

        var only = Assert.Single(events);
        Assert.Equal(mine, only.Id);
        Assert.Equal(100, Assert.Single(Assert.Single(only.Shows).TicketTypes).Capacity);
        await Assert.ThrowsAsync<ValidationException>(() => Queries(db).GetMyEventsByIdsAsync(
            Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToArray(), Organizer, Organization));
    }

    private static OrganizerEventQueries Queries(CatalogDbContext db) =>
        new(new CatalogRepository(db), new FixedClock(Now));

    private static Guid Seed(
        CatalogDbContext db, string title, EventStatus status, DateTime startAt,
        Guid? organizerId = null, Guid? organizationId = null, Guid? venueId = null)
    {
        var aggregate = Event.Create(
            title, null, null, venueId is null ? EventMode.Online : EventMode.Offline, venueId: venueId, bannerMediaId: Guid.NewGuid(),
            bannerMobileMediaId: null, deliveryMode: null, refundPolicy: null,
            supportContactName: null, supportContactPhone: null, seoKeywords: null,
            bankName: null, bankAccountNumber: null, bankAccountHolder: null, bankBranch: null,
            organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: organizerId ?? Organizer, startAt: startAt, endAt: startAt.AddHours(3),
            now: Now, organizationId: organizationId ?? Organization);

        // Đi đúng đường đi của domain thay vì set property (property là private set):
        // SubmitForReview chỉ chấp nhận event có banner, ≥1 suất và mọi suất có hạng vé.
        var show = aggregate.AddShow(startAt, startAt.AddHours(2), Now);
        show.AddTicketType(
            seatMapSectionId: null, name: "Vé thường", price: 200_000m, capacity: 100,
            minPerOrder: 1, maxPerOrder: 10, description: null, imageMediaId: null,
            saleStartAt: Now.AddDays(-30), saleEndAt: startAt, now: Now);

        if (status != EventStatus.Draft)
        {
            // `autoApprove: false` là cách DUY NHẤT để một event thật sự nằm ở
            // PendingReview — mặc định duyệt ngay thì tab "Chờ duyệt" không bao giờ có dữ liệu
            // và test sẽ "xanh" vì lý do sai.
            aggregate.SubmitForReview(autoApprove: status != EventStatus.PendingReview, now: Now);
        }
        if (status == EventStatus.Cancelled) aggregate.Cancel("organizer", Now);
        if (status == EventStatus.Completed)
        {
            show.MarkOngoing(Now);
            show.MarkCompleted(Now);
            aggregate.MarkCompleted(Now);
        }

        db.Events.Add(aggregate);
        db.SaveChanges();
        return aggregate.Id;
    }
}