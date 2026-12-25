using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Services;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

/// <summary>
/// Server-side paging/filter cho GET /api/catalog/events — chống unbounded response.
/// Seed theo flow chuẩn: create → show → ticket type → submit (auto-approve → Published).
/// </summary>
public sealed class PublicEventSearchTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTime BaseDate = new(2030, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Create_WithCategories_CanMapResponseBeforeReloadingAggregate()
    {
        var (db, repository, media, _) = NewHarness();
        var created = await new CreateEventCommandHandler(repository, media, NullLogger<CreateEventCommandHandler>.Instance)
            .HandleAsync(new CreateEventCommand(
                Title: "Categorized event", Description: null, CategorySlugs: ["live-music"], Mode: EventMode.Online,
                VenueId: null, BannerMediaId: media.AddReadyBanner(), BannerMobileMediaId: null, DeliveryMode: null,
                RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null,
                BankName: null, BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
                OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null, OrganizerId: Organizer,
                StartAt: BaseDate, EndAt: BaseDate.AddDays(1), OrganizationId: Organization));

        var dto = created.ToDto();

        Assert.Equal(["live-music"], dto.CategorySlugs);
        Assert.Equal(["Nhạc sống"], dto.CategoryNames);
    }

    private static (CatalogDbContext Db, CatalogRepository Repository, StubMediaReader Media, FakeOutboxRepository Outbox) NewHarness()
    {
        var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-search-{Guid.NewGuid():N}").Options);
        db.EventCategories.AddRange(CategoryCatalog.All.Select((category, index) =>
            EventCategory.Create(category.Slug, category.Name, index + 1)));
        db.SaveChanges();
        return (db, new CatalogRepository(db), new StubMediaReader(), new FakeOutboxRepository());
    }

    /// <summary>Creates a real live-map service backed by the Catalog EF scope.</summary>
    private static async Task<(VenueMapService Service, MapDefinitionDbContext Db, Guid SectionId)> CreateLiveMapAsync(
        CatalogDbContext catalogDb, Guid venueId)
    {
        var mapDb = new MapDefinitionDbContext(new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseInMemoryDatabase($"catalog-mapdef-{Guid.NewGuid():N}").Options);
        var service = new VenueMapService(
            mapDb,
            new CatalogMapDefinitionVenueScope(catalogDb),
            new StubMapVersionReader(),
            new StubMediaReader());
        var saved = await service.SaveVenueMapAsync(
            venueId,
            LiveMapRequest(null, 20),
            Organizer,
            Organization);
        return (service, mapDb, saved.Sections.Single().Id);
    }

    private static SaveVenueMapRequest LiveMapRequest(Guid? sectionId, int capacity, long? expectedVersion = null)
        => new(null, 0, [
            new SectionRequest(sectionId, "Shared section", 0, [0, 0, 10, 0, 10, 10], "#3b82f6", capacity, null)
        ], ExpectedVersion: expectedVersion);

    private static Event NewCapacityEvent(
        Guid venueId, int showCount, Guid? bannerMediaId = null, EventMode mode = EventMode.Offline)
    {
        var ev = Event.Create(
            title: "Capacity event", description: null, category: null, mode: mode,
            venueId: venueId, bannerMediaId: bannerMediaId, bannerMobileMediaId: null, deliveryMode: null,
            refundPolicy: null, supportContactName: null, supportContactPhone: null, seoKeywords: null,
            bankName: null, bankAccountNumber: null, bankAccountHolder: null, bankBranch: null,
            organizerName: null, organizerInfo: null, organizerLogoMediaId: null, organizerId: Organizer,
            startAt: BaseDate, endAt: BaseDate.AddDays(2), organizationId: Organization);
        for (var i = 0; i < showCount; i++)
            ev.AddShow(BaseDate.AddHours(1 + i * 3), BaseDate.AddHours(2 + i * 3));
        return ev;
    }

    /// <summary>Publish 1 event theo flow chuẩn; trả về start date đã seed.</summary>
    private static async Task PublishEventAsync(
        CatalogRepository repository, StubMediaReader media, FakeOutboxRepository outbox,
        string title, IReadOnlyList<string> categories, DateTime startAt, bool isFeatured = false)
    {
        var ev = await new CreateEventCommandHandler(repository, media, NullLogger<CreateEventCommandHandler>.Instance)            .HandleAsync(new CreateEventCommand(
                Title: title, Description: null, CategorySlugs: categories, Mode: EventMode.Online, VenueId: null,
                BannerMediaId: media.AddReadyBanner(), BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null,
                SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null,
                BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
                OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
                OrganizerId: Organizer, StartAt: startAt, EndAt: startAt.AddDays(2), IsFeatured: isFeatured, OrganizationId: Organization));
        var show = await new CreateShowCommandHandler(repository, NullLogger<CreateShowCommandHandler>.Instance)
            .HandleAsync(new CreateShowCommand(ev.Id, Organizer, startAt.AddDays(1), startAt.AddDays(2), OrganizationId: Organization));
        await new CreateTicketTypeCommandHandler(repository, new StubMapVersionReader(), media, NullLogger<CreateTicketTypeCommandHandler>.Instance)
            .HandleAsync(new CreateTicketTypeCommand(
                ShowId: show.Id, OrganizerId: Organizer, SeatMapSectionId: null, Name: "GA",
                Price: 100m, Capacity: 50, MinPerOrder: 1, MaxPerOrder: 4,
                Description: null, ImageMediaId: null,
                SaleStartAt: startAt.AddDays(-1), SaleEndAt: startAt.AddDays(2), OrganizationId: Organization));
        await new SubmitEventCommandHandler(repository, outbox,
            new Ticketing.Catalog.Options.CatalogOptions { AutoApproveEvents = true },
            new StubMapVersionReader(), StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance)
            .HandleAsync(new SubmitEventCommand(ev.Id, Organizer, Organization));
    }

    [Fact]
    public async Task Search_ReturnsRequestedPage_WithTotalCount()
    {
        var (db, repository, media, outbox) = NewHarness();
        for (var i = 0; i < 5; i++)
        {
            await PublishEventAsync(repository, media, outbox, $"Rock Fest {i}", ["live-music"], BaseDate.AddDays(i));
        }

        var page2 = await repository.SearchPublicEventsAsync(new PublicEventFilter { Page = 2, PageSize = 2 });

        Assert.Equal(5, page2.TotalCount);
        Assert.Equal(2, page2.Items.Count);
        Assert.Equal(3, page2.TotalPages);
        Assert.True(page2.HasNext);
        Assert.True(page2.HasPrevious);
    }

    [Fact]
    public async Task Search_FiltersByTitleAndCategory()
    {
        var (db, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Rock Concert", ["live-music"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Jazz Night", ["live-music"], BaseDate.AddDays(1));
        await PublishEventAsync(repository, media, outbox, "Rock Fest", ["sport"], BaseDate.AddDays(2));
        await PublishEventAsync(repository, media, outbox, "Rock Uncategorized", [], BaseDate.AddDays(3));

        var byTitle = await repository.SearchPublicEventsAsync(new PublicEventFilter { Q = "rock", PageSize = 50 });
        Assert.Equal(3, byTitle.TotalCount);
        Assert.All(byTitle.Items, e => Assert.Contains("Rock", e.Title));

        var byCategory = await repository.SearchPublicEventsAsync(new PublicEventFilter { CategorySlugs = ["sport"], PageSize = 50 });
        Assert.Equal(1, byCategory.TotalCount);
        Assert.Equal("Rock Fest", byCategory.Items[0].Title);
    }

    [Fact]
    public async Task Search_CategoryExcludesUncategorizedEvents()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Live Music", ["live-music"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Uncategorized", [], BaseDate.AddDays(1));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            CategorySlugs = ["live-music"],
            PageSize = 50
        });

        Assert.Single(result.Items);
        Assert.Equal("Live Music", result.Items[0].Title);
    }

    [Fact]
    public async Task Search_FiltersByDateRange()
    {
        var (db, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Early Event", ["live-music"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Late Event", ["live-music"], BaseDate.AddDays(10));

        var window = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            From = BaseDate.AddDays(5),
            To = BaseDate.AddDays(20),
            PageSize = 50
        });

        Assert.Equal(1, window.TotalCount);
        Assert.Equal("Late Event", window.Items[0].Title);
    }

    [Fact]
    public async Task Search_ToIncludesTheEntireUtcDay()
    {
        var (db, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Boundary Event", ["live-music"], BaseDate.AddDays(10));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            To = BaseDate.AddDays(10),
            PageSize = 50
        });

        Assert.Equal(1, result.TotalCount);
        Assert.Equal("Boundary Event", result.Items[0].Title);
    }

    [Fact]
    public async Task Search_UncategorizedIgnoresCategoryFilter()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Categorized", ["sport"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Uncategorized", [], BaseDate.AddDays(1));

        var result = await new PublicEventQueries(repository).SearchPublicEventsAsync(new PublicEventFilter
        {
            CategorySlugs = ["sport"],
            Uncategorized = true,
            PageSize = 50
        });

        Assert.Single(result.Items);
        Assert.Equal("Uncategorized", result.Items[0].Title);
    }

    [Fact]
    public async Task Search_FeaturedReturnsOnlyFeaturedEvents()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Featured", ["sport"], BaseDate, isFeatured: true);
        await PublishEventAsync(repository, media, outbox, "Regular", ["sport"], BaseDate.AddDays(1));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            Featured = true,
            PageSize = 50
        });

        Assert.Single(result.Items);
        Assert.Equal("Featured", result.Items[0].Title);
    }

    [Fact]
    public async Task Search_SupportsQueryWithFeaturedAndDateRange()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Weekend Featured", ["live-music"], BaseDate.AddDays(5), true);
        await PublishEventAsync(repository, media, outbox, "Weekend Regular", ["live-music"], BaseDate.AddDays(6));
        await PublishEventAsync(repository, media, outbox, "Outside Featured", ["live-music"], BaseDate.AddDays(10), true);

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            Q = "weekend",
            Featured = true,
            From = BaseDate.AddDays(5),
            To = BaseDate.AddDays(6),
            PageSize = 50
        });

        Assert.Single(result.Items);
        Assert.Equal("Weekend Featured", result.Items[0].Title);
    }

    [Fact]
    public async Task Search_SupportsQueryWithCategory()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Rock Live", ["live-music"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Rock Sport", ["sport"], BaseDate.AddDays(1));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            Q = "rock",
            CategorySlugs = ["live-music"],
            PageSize = 50
        });

        Assert.Single(result.Items);
        Assert.Equal("Rock Live", result.Items[0].Title);
    }

    [Fact]
    public async Task Search_TrendingOrderingIsDeterministic()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Later", ["sport"], BaseDate.AddDays(2));
        await PublishEventAsync(repository, media, outbox, "Earlier", ["sport"], BaseDate);

        var filter = new PublicEventFilter { Sort = "trending", PageSize = 50 };
        var first = await repository.SearchPublicEventsAsync(filter);
        var second = await repository.SearchPublicEventsAsync(filter);

        Assert.Equal(["Earlier", "Later"], first.Items.Select(item => item.Title));
        Assert.Equal(first.Items.Select(item => item.Id), second.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Search_TrendingViaQueries_OrdersByTicketSalesScoreBeforePaging()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Quiet", ["sport"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Hot", ["sport"], BaseDate.AddDays(2));
        await PublishEventAsync(repository, media, outbox, "Warm", ["sport"], BaseDate.AddDays(1));

        var scores = new StubTrendingScores();
        var queries = new PublicEventQueries(repository, scores);
        // Mặc định: Earlier ("Quiet") trước "Warm" trước "Hot". Điểm bán vé phải đảo ngược thứ tự đó.
        var all = await queries.SearchPublicEventsAsync(
            new PublicEventFilter { Sort = "trending", PageSize = 50 });
        // Điểm tra theo show Id: gán điểm cho mọi show của sự kiện tương ứng.
        foreach (var item in all.Items)
        {
            var score = item.Title switch { "Hot" => 100d, "Warm" => 10d, _ => 0d };
            foreach (var show in item.Shows)
            {
                scores.Scores[show.Id] = score;
            }
        }

        var ranked = await queries.SearchPublicEventsAsync(
            new PublicEventFilter { Sort = "trending", PageSize = 50 });
        Assert.Equal(["Hot", "Warm", "Quiet"], ranked.Items.Select(e => e.Title));

        // Điểm được áp trước phân trang: trang 1 (size 2) lấy đúng top-2 theo điểm.
        var page1 = await queries.SearchPublicEventsAsync(
            new PublicEventFilter { Sort = "trending", Page = 1, PageSize = 2 });
        Assert.Equal(["Hot", "Warm"], page1.Items.Select(e => e.Title));
        Assert.Equal(3, page1.TotalCount);
    }

    [Fact]
    public async Task Search_TrendingViaQueries_FallsBackToDefaultOrderWhenScoresUnavailable()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Later", ["sport"], BaseDate.AddDays(2));
        await PublishEventAsync(repository, media, outbox, "Earlier", ["sport"], BaseDate);

        // Reader lỗi phải ném ra ngoài nhưng danh sách vẫn trả theo thứ tự mặc định.
        var queries = new PublicEventQueries(repository, new ThrowingTrendingScores());
        var result = await queries.SearchPublicEventsAsync(
            new PublicEventFilter { Sort = "trending", PageSize = 50 });

        Assert.Equal(["Earlier", "Later"], result.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task Search_TrendingViaQueries_SharesCachedRankingAcrossPagesUntilItExpires()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Quiet", ["sport"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Hot", ["sport"], BaseDate.AddDays(1));
        var all = await new PublicEventQueries(repository).SearchPublicEventsAsync(new PublicEventFilter { PageSize = 50 });
        var scores = new StubTrendingScores();
        foreach (var show in all.Items.Single(e => e.Title == "Hot").Shows) scores.Scores[show.Id] = 100;
        var cache = new Ticketing.Infrastructure.Caching.MemoryCacheStore(
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            new Ticketing.Infrastructure.Caching.MemoryKeyedLockProvider());
        var queries = new PublicEventQueries(repository, scores, cache);

        var page1 = await queries.SearchPublicEventsAsync(new PublicEventFilter { Sort = "trending", Page = 1, PageSize = 1 });
        // Điểm đổi sau khi thứ hạng đã cache: trang 2 vẫn dùng đúng thứ hạng cũ, không trùng/thiếu sự kiện.
        scores.Scores.Clear();
        var page2 = await queries.SearchPublicEventsAsync(new PublicEventFilter { Sort = "trending", Page = 2, PageSize = 1 });

        Assert.Equal(["Hot"], page1.Items.Select(e => e.Title));
        Assert.Equal(["Quiet"], page2.Items.Select(e => e.Title));
        Assert.Equal(2, page2.TotalCount);
    }

    [Fact]
    public async Task CachedPublicValues_RoundTripThroughRedisJson()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Round trip", ["sport"], BaseDate);
        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter { PageSize = 10 });
        // Cùng tuỳ chọn với RedisCacheStore: giá trị cache phải đọc lại được nguyên vẹn sau deploy.
        var options = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };

        var copy = System.Text.Json.JsonSerializer.Deserialize<Ticketing.Core.Models.Paging.PagedResult<Ticketing.Catalog.Application.Dtos.PublicEventDto>>(
            System.Text.Json.JsonSerializer.Serialize(result, options), options)!;
        var ranking = System.Text.Json.JsonSerializer.Deserialize<PublicEventQueries.TrendingRanking>(
            System.Text.Json.JsonSerializer.Serialize(new PublicEventQueries.TrendingRanking { EventIds = [result.Items[0].Id], Scored = true }, options), options)!;

        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(result, options), System.Text.Json.JsonSerializer.Serialize(copy, options));
        Assert.True(copy.HasNext == result.HasNext && copy.TotalCount == 1);
        Assert.Equal([result.Items[0].Id], ranking.EventIds);
        Assert.True(ranking.Scored);
    }

    private sealed class StubTrendingScores : Ticketing.Core.Contracts.IShowTrendingScoreReader
    {
        public Dictionary<Guid, double> Scores { get; } = new();

        public Task<IReadOnlyDictionary<Guid, double>> GetScoresAsync(
            IReadOnlyCollection<Guid> showIds, DateTime asOfUtc, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, double>>(Scores);
    }

    private sealed class ThrowingTrendingScores : Ticketing.Core.Contracts.IShowTrendingScoreReader
    {
        public Task<IReadOnlyDictionary<Guid, double>> GetScoresAsync(
            IReadOnlyCollection<Guid> showIds, DateTime asOfUtc, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("scores unavailable");
    }

    [Theory]
    [InlineData("catalog")]
    [InlineData("category")]
    [InlineData("trending")]
    [InlineData("featured")]
    [InlineData("uncategorized")]
    [InlineData("date-range")]
    [InlineData("ongoing")]
    public async Task Search_PrioritizesLiveEventsEndingSoon_BeforePagingInEverySection(string section)
    {
        var (db, repository, _, _) = NewHarness();
        var now = DateTime.UtcNow;
        var category = section == "uncategorized" ? null : db.EventCategories.Single(c => c.Slug == "live-music");
        // Show end times deliberately disagree with event end times: order by the event's EndAt.
        var later = NewOrderingEvent("Live later", now.AddHours(-1), now.AddHours(4), category,
            now.AddHours(-1), now.AddMinutes(10), ShowStatus.Ongoing);
        var sooner = NewOrderingEvent("Live sooner", now.AddHours(-2), now.AddHours(3), category,
            now.AddHours(-1), now.AddHours(2), ShowStatus.Ongoing);
        var upcoming = NewOrderingEvent("Upcoming", now.AddDays(1), now.AddDays(2), category,
            now.AddDays(1), now.AddDays(2), ShowStatus.Scheduled);
        db.Events.AddRange(upcoming, later, sooner);
        await db.SaveChangesAsync();
        var filter = new PublicEventFilter
        {
            CategorySlugs = section == "category" ? ["live-music"] : [],
            Featured = section == "featured",
            Uncategorized = section == "uncategorized",
            Sort = section == "trending" ? "trending" : null,
            From = section == "date-range" ? now.AddDays(-1).Date : null,
            To = section == "date-range" ? now.AddDays(2).Date : null,
            Ongoing = section == "ongoing",
            PageSize = 1
        };

        var first = await repository.SearchPublicEventsAsync(filter);
        var second = await repository.SearchPublicEventsAsync(filter with { Page = 2 });
        var repeat = await repository.SearchPublicEventsAsync(filter);
        Assert.Equal(section == "ongoing" ? 2 : 3, first.TotalCount);
        Assert.Equal(sooner.Id, Assert.Single(first.Items).Id);
        Assert.Equal(later.Id, Assert.Single(second.Items).Id);
        Assert.Equal(first.Items.Select(e => e.Id), repeat.Items.Select(e => e.Id));
        if (section != "ongoing")
        {
            var third = await repository.SearchPublicEventsAsync(filter with { Page = 3 });
            Assert.Equal(upcoming.Id, Assert.Single(third.Items).Id);
        }
    }

    [Fact]
    public async Task Search_DoesNotPromoteFutureExpiredCancelledOrCompletedShows()
    {
        var (db, repository, _, _) = NewHarness();
        var now = DateTime.UtcNow;
        var live = NewOrderingEvent("Live", now.AddHours(-2), now.AddHours(5), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Ongoing);
        var future = NewOrderingEvent("Future marked ongoing", now.AddHours(-2), now.AddHours(5), null,
            now.AddHours(1), now.AddHours(2), ShowStatus.Ongoing);
        var expired = NewOrderingEvent("Expired marked ongoing", now.AddHours(-2), now.AddHours(5), null,
            now.AddHours(-2), now.AddHours(-1), ShowStatus.Ongoing);
        var cancelled = NewOrderingEvent("Cancelled show", now.AddHours(-2), now.AddHours(5), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Cancelled);
        var completed = NewOrderingEvent("Completed show", now.AddHours(-2), now.AddHours(5), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Completed);
        var scheduled = NewOrderingEvent("Scheduled show", now.AddHours(-2), now.AddHours(5), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Scheduled);
        db.Events.AddRange(future, expired, cancelled, completed, scheduled, live);
        await db.SaveChangesAsync();

        var all = await repository.SearchPublicEventsAsync(new PublicEventFilter { PageSize = 50 });
        var onlyLive = await repository.SearchPublicEventsAsync(new PublicEventFilter { Ongoing = true });
        Assert.Equal(6, all.TotalCount);
        Assert.Equal(live.Id, all.Items[0].Id);
        Assert.Equal(live.Id, Assert.Single(onlyLive.Items).Id);
    }

    [Fact]
    public async Task Search_LiveTiesUseStableIdsAndLegacyListUsesTheSamePriority()
    {
        var (db, repository, _, _) = NewHarness();
        var now = DateTime.UtcNow;
        var first = NewOrderingEvent("Live A", now.AddHours(-1), now.AddHours(1), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Ongoing);
        var second = NewOrderingEvent("Live B", now.AddHours(-1), now.AddHours(1), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Ongoing);
        var upcoming = NewOrderingEvent("Upcoming", now.AddDays(1), now.AddDays(2), null,
            now.AddDays(1), now.AddDays(2), ShowStatus.Scheduled);
        db.Events.AddRange(upcoming, second, first);
        await db.SaveChangesAsync();
        var expected = new[] { first.Id, second.Id }.OrderBy(id => id).Append(upcoming.Id).ToArray();
        var paged = await repository.SearchPublicEventsAsync(new PublicEventFilter());
        var legacy = await repository.GetPublicEventsAsync();
        Assert.Equal(expected, paged.Items.Select(e => e.Id));
        Assert.Equal(expected, legacy.Select(e => e.Id));
    }

    internal static Event NewOrderingEvent(string title, DateTime startAt, DateTime endAt,
        EventCategory? category, DateTime showStart, DateTime showEnd, ShowStatus status, Guid? organizationId = null,
        DateTime? nextShowStart = null)
    {
        var aggregate = Event.Create(
            title, null, null, EventMode.Online, null, Guid.NewGuid(), null,
            null, null, null, null, null, null, null, null, null, null, null, null,
            Organizer, startAt, endAt, isFeatured: true, organizationId: organizationId ?? Organization);
        if (category is not null) aggregate.SetCategories([category]);
        var show = aggregate.AddShow(showStart, showEnd);
        show.AddTicketType(null, "GA", 100m, 50, 1, 4, null, null, startAt.AddDays(-1), endAt);
        if (nextShowStart is { } nextStart)
        {
            var next = aggregate.AddShow(nextStart, endAt);
            next.AddTicketType(null, "GA", 100m, 50, 1, 4, null, null, startAt.AddDays(-1), endAt);
        }
        aggregate.SubmitForReview(autoApprove: true);
        if (status is ShowStatus.Ongoing or ShowStatus.Completed) show.MarkOngoing();
        if (status == ShowStatus.Completed) show.MarkCompleted();
        if (status == ShowStatus.Cancelled) show.Cancel();
        return aggregate;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("trending")]
    public async Task Search_GroupsLifecycleBeforePaging_AndUsesNextShowForRecurringEvents(string? sort)
    {
        var (db, repository, _, _) = NewHarness();
        var expected = NewLifecycleOrderingEvents(DateTime.UtcNow, Organization);
        db.Events.AddRange(expected.Reverse());
        await db.SaveChangesAsync();
        var ids = new List<Guid>();
        for (var page = 1; page <= expected.Length; page++)
        {
            var result = await repository.SearchPublicEventsAsync(new PublicEventFilter { Page = page, PageSize = 1, Sort = sort });
            ids.Add(Assert.Single(result.Items).Id);
            Assert.Equal(expected.Length, result.TotalCount);
        }
        Assert.Equal(expected.Select(e => e.Id), ids);
    }

    internal static Event[] NewLifecycleOrderingEvents(DateTime now, Guid organizationId)
    {
        var live = NewOrderingEvent("Live", now.AddHours(-1), now.AddHours(1), null,
            now.AddHours(-1), now.AddHours(1), ShowStatus.Ongoing, organizationId);
        var near = NewOrderingEvent("Next tomorrow", now.AddDays(1), now.AddDays(1).AddHours(2), null,
            now.AddDays(1), now.AddDays(1).AddHours(2), ShowStatus.Scheduled, organizationId);
        var recurring = NewOrderingEvent("Old first show, next in two days", now.AddDays(-10), now.AddDays(2).AddHours(2), null,
            now.AddDays(-10), now.AddDays(-10).AddHours(2), ShowStatus.Completed, organizationId, nextShowStart: now.AddDays(2));
        var far = NewOrderingEvent("Next in five days", now.AddDays(5), now.AddDays(6), null,
            now.AddDays(5), now.AddDays(6), ShowStatus.Scheduled, organizationId);
        var past = NewOrderingEvent("Finished yesterday", now.AddDays(-1), now.AddDays(-1).AddHours(2), null,
            now.AddDays(-1), now.AddDays(-1).AddHours(2), ShowStatus.Completed, organizationId);
        past.MarkCompleted();
        var stale = NewOrderingEvent("Stale event end with no remaining shows", now.AddDays(-3), now.AddDays(3), null,
            now.AddDays(-3), now.AddDays(-3).AddHours(2), ShowStatus.Completed, organizationId);
        var cancelled = NewOrderingEvent("Only cancelled future show", now.AddDays(-4), now.AddDays(8), null,
            now.AddDays(7), now.AddDays(8), ShowStatus.Cancelled, organizationId);
        return [live, near, recurring, far, past, stale, cancelled];
    }

    [Fact]
    public async Task Query_ClampsOversizedPageSize()
    {
        var (db, repository, media, outbox) = NewHarness();
        var queries = new PublicEventQueries(repository);

        var page = await queries.SearchPublicEventsAsync(new PublicEventFilter { Page = 0, PageSize = 10_000 });

        Assert.Equal(1, page.PageNumber);
        Assert.Equal(PublicEventQueries.MaxPageSize, page.PageSize);
    }

    [Fact]
    public async Task Search_FiltersByAnyRequestedCategoryWithoutDuplicates()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Both", ["live-music", "stage-art"], BaseDate);
        await PublishEventAsync(repository, media, outbox, "Sport", ["sport"], BaseDate.AddDays(1));
        await PublishEventAsync(repository, media, outbox, "Food", ["food"], BaseDate.AddDays(2));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            CategorySlugs = ["live-music", "sport"],
            PageSize = 50
        });

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.Items.Select(item => item.Id).Distinct().Count());
        Assert.Equal(["Both", "Sport"], result.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task Search_UnknownCategoryReturnsEmpty()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Known", ["live-music"], BaseDate);

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            CategorySlugs = ["does-not-exist"],
            PageSize = 50
        });

        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public async Task Search_CategoryPagingIsStable()
    {
        var (_, repository, media, outbox) = NewHarness();
        for (var i = 0; i < 5; i++)
            await PublishEventAsync(repository, media, outbox, $"Event {i}", ["live-music"], BaseDate.AddDays(i));

        var first = await repository.SearchPublicEventsAsync(new PublicEventFilter { CategorySlugs = ["live-music"], Page = 1, PageSize = 2 });
        var second = await repository.SearchPublicEventsAsync(new PublicEventFilter { CategorySlugs = ["live-music"], Page = 2, PageSize = 2 });

        Assert.Equal(["Event 0", "Event 1"], first.Items.Select(item => item.Title));
        Assert.Equal(["Event 2", "Event 3"], second.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task Search_ReturnsOnlyPublicStatuses()
    {
        var (db, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Published", ["live-music"], BaseDate);
        var draft = await new CreateEventCommandHandler(repository, media, NullLogger<CreateEventCommandHandler>.Instance)
            .HandleAsync(new CreateEventCommand("Draft", null, ["live-music"], EventMode.Online, null,
                media.AddReadyBanner(), null, null, null, null, null, null, null, null, null, null, null, null,
                null, Organizer, BaseDate.AddDays(10), BaseDate.AddDays(12), OrganizationId: Organization));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter { CategorySlugs = ["live-music"], PageSize = 50 });

        Assert.Single(result.Items);
        Assert.Equal("Published", result.Items[0].Title);
        Assert.Equal(EventStatus.Draft, db.Events.Single(eventEntity => eventEntity.Id == draft.Id).Status);
    }

    [Fact]
    public async Task PublicDto_ExcludesCancelledShowsButKeepsCompleted()
    {
        var (_, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Live event", ["live-music"], BaseDate);
        var eventAggregate = Event.Create(
            title: "Mixed shows", description: null, category: null, mode: EventMode.Online,
            venueId: null, bannerMediaId: media.AddReadyBanner(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: BaseDate, endAt: BaseDate.AddDays(2), organizationId: Organization);
        var scheduled = eventAggregate.AddShow(BaseDate.AddHours(1), BaseDate.AddHours(2));
        var cancelled = eventAggregate.AddShow(BaseDate.AddHours(3), BaseDate.AddHours(4));
        var completed = eventAggregate.AddShow(BaseDate.AddHours(5), BaseDate.AddHours(6));
        foreach (var show in new[] { scheduled, cancelled, completed })
        {
            show.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null,
                BaseDate.AddDays(-1), BaseDate.AddDays(2));
        }
        cancelled.Cancel(BaseDate.AddDays(-1));
        completed.MarkOngoing();
        completed.MarkCompleted();
        eventAggregate.SubmitForReview(autoApprove: true, now: BaseDate);

        var dto = eventAggregate.ToPublicDto();

        Assert.Equal([scheduled.Id, completed.Id], dto.Shows!.Select(show => show.Id).ToArray());
        Assert.DoesNotContain(dto.Shows!, show => show.Id == cancelled.Id);
    }

    [Fact]
    public void PublicDto_OrdersShowsOngoingFirstThenUpcomingThenPast_AndTicketsByPrice()
    {
        var now = new DateTime(2030, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        var eventAggregate = Event.Create(
            title: "Ordering event", description: null, category: null, mode: EventMode.Online,
            venueId: null, bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: now.AddDays(-10), endAt: now.AddDays(10),
            organizationId: Organization);

        // Deliberately add out of display order: past first, then the nearest upcoming,
        // then a still-Scheduled show whose window already started.
        var pastOlder = eventAggregate.AddShow(now.AddDays(-5), now.AddDays(-5).AddHours(2));
        var pastRecent = eventAggregate.AddShow(now.AddDays(-1), now.AddDays(-1).AddHours(2));
        var upcomingFar = eventAggregate.AddShow(now.AddDays(3), now.AddDays(3).AddHours(2));
        var upcomingNear = eventAggregate.AddShow(now.AddDays(1), now.AddDays(1).AddHours(2));
        var liveScheduled = eventAggregate.AddShow(now.AddHours(-1), now.AddHours(2));
        var liveOngoing = eventAggregate.AddShow(now.AddHours(-2), now.AddHours(1));
        var cancelled = eventAggregate.AddShow(now.AddHours(5), now.AddDays(1));

        // Scheduled with a window in the past: past by clock even without Completed status.
        var expiredScheduled = eventAggregate.AddShow(now.AddDays(-2), now.AddDays(-2).AddHours(2));

        // Vé phải thêm trước khi chuyển trạng thái đóng: Completed/Cancelled chặn AddTicketType,
        // và SubmitForReview yêu cầu mọi suất active đều có ít nhất một hạng vé.
        foreach (var show in new[] { liveScheduled, upcomingNear, pastRecent })
        {
            show.AddTicketType(null, "VIP", 500m, 10, 1, 4, null, null, now.AddDays(-20), now.AddDays(20));
            show.AddTicketType(null, "Standard", 200m, 10, 1, 4, null, null, now.AddDays(-20), now.AddDays(20));
            show.AddTicketType(null, "Early bird", 100m, 10, 1, 4, null, null, now.AddDays(-20), now.AddDays(20));
        }
        foreach (var show in new[] { pastOlder, upcomingFar, liveOngoing, expiredScheduled, cancelled })
        {
            show.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null, now.AddDays(-20), now.AddDays(20));
        }

        eventAggregate.SubmitForReview(autoApprove: true, now: now.AddDays(-11));

        liveOngoing.MarkOngoing();
        pastRecent.MarkOngoing();
        pastRecent.MarkCompleted();
        cancelled.Cancel(now.AddDays(-1));

        var dto = eventAggregate.ToPublicDto(now);

        // Ongoing window first (earliest StartAt wins the tie), then upcoming by StartAt,
        // then past with the most recent EndAt first. Cancelled is excluded entirely.
        Assert.Equal(
            [liveOngoing.Id, liveScheduled.Id, upcomingNear.Id, upcomingFar.Id,
             pastRecent.Id, expiredScheduled.Id, pastOlder.Id],
            dto.Shows!.Select(show => show.Id).ToArray());
        Assert.DoesNotContain(dto.Shows!, show => show.Id == cancelled.Id);

        // Within each show, ticket types are cheapest first.
        Assert.Equal(["Early bird", "Standard", "VIP"],
            dto.Shows!.Single(show => show.Id == liveScheduled.Id).TicketTypes!.Select(ticket => ticket.Name).ToArray());
        Assert.Equal([100m, 200m, 500m],
            dto.Shows!.Single(show => show.Id == upcomingNear.Id).TicketTypes!.Select(ticket => ticket.Price).ToArray());
        Assert.All(dto.Shows!, show =>
            Assert.Equal(show.TicketTypes!.OrderBy(ticket => ticket.Price).Select(ticket => ticket.Id),
                show.TicketTypes!.Select(ticket => ticket.Id)));
    }

    [Fact]
    public void PublicDto_OrganizerOrderIsUnchanged()
    {
        // Guard the boundary of the change: only the public projection is reordered.
        var now = new DateTime(2030, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        var eventAggregate = Event.Create(
            title: "Organizer order", description: null, category: null, mode: EventMode.Online,
            venueId: null, bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: now.AddDays(-1), endAt: now.AddDays(5),
            organizationId: Organization);
        var first = eventAggregate.AddShow(now.AddDays(2), now.AddDays(2).AddHours(2));
        var second = eventAggregate.AddShow(now.AddDays(1), now.AddDays(1).AddHours(2));
        first.AddTicketType(null, "Expensive", 900m, 10, 1, 4, null, null, now.AddDays(-10), now.AddDays(10));
        first.AddTicketType(null, "Cheap", 100m, 10, 1, 4, null, null, now.AddDays(-10), now.AddDays(10));

        var organizerDto = eventAggregate.ToDto();
        Assert.Equal([first.Id, second.Id], organizerDto.Shows.Select(show => show.Id).ToArray());
        Assert.Equal(["Expensive", "Cheap"],
            organizerDto.Shows[0].TicketTypes.Select(ticket => ticket.Name).ToArray());
    }

    [Fact]
    public async Task PublicShowMap_UsesAssignedSnapshotOnlyForPublicEvents()
    {
        var (db, repository, media, _) = NewHarness();
        var venueId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var eventAggregate = Event.Create(
            title: "Seated show", description: null, category: null, mode: EventMode.Offline,
            venueId: venueId, bannerMediaId: media.AddReadyBanner(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: BaseDate, endAt: BaseDate.AddDays(2), organizationId: Organization);
        var show = eventAggregate.AddShow(BaseDate.AddHours(1), BaseDate.AddHours(2));
        show.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        show.AssignMapVersion(versionId);
        eventAggregate.SubmitForReview(autoApprove: true, now: BaseDate);
        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();

        var maps = new StubMapVersionReader();
        var expected = new VenueMapDto(
            venueId, null, 0, null, 1,
            [new MapSectionDto(sectionId, "A", 0, null, null, 10, 0, [])]);
        maps.Seed(versionId, expected);
        await repository.MaterializeLegacyShowMapAsync(show.Id, expected);
        await db.SaveChangesAsync();
        var queries = new PublicEventQueries(repository);

        var result = await queries.GetPublicShowMapAsync(show.Id, maps);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(expected, result));

        var foreignVersionId = Guid.NewGuid();
        maps.Seed(foreignVersionId, expected with { VenueId = Guid.NewGuid() });
        show.AssignMapVersion(foreignVersionId);
        await db.SaveChangesAsync();
        // Changing only the legacy pointer cannot replace the copied show map.
        Assert.True(MapSnapshotEquivalence.AreEquivalent(expected, await queries.GetPublicShowMapAsync(show.Id, maps)));

        show.AssignMapVersion(versionId);
        await db.SaveChangesAsync();
        show.Cancel(BaseDate.AddHours(2));
        await db.SaveChangesAsync();
        Assert.Null(await queries.GetPublicShowMapAsync(show.Id, maps));

        eventAggregate.Cancel("test", BaseDate.AddDays(2));
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => queries.GetPublicShowMapAsync(show.Id, maps));
    }

    [Fact]
    public async Task PublicMapImageReader_AllowsImageReusedByAnotherPublicVersion()
    {
        var (db, repository, media, _) = NewHarness();
        var venueId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var firstVersionId = Guid.NewGuid();
        var secondVersionId = Guid.NewGuid();
        var eventAggregate = Event.Create(
            title: "Shared map", description: null, category: null, mode: EventMode.Offline,
            venueId: venueId, bannerMediaId: media.AddReadyBanner(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: BaseDate, endAt: BaseDate.AddDays(2), organizationId: Organization);
        var firstShow = eventAggregate.AddShow(BaseDate.AddHours(1), BaseDate.AddHours(2));
        var secondShow = eventAggregate.AddShow(BaseDate.AddDays(1), BaseDate.AddDays(1).AddHours(1));
        firstShow.AddTicketType(null, "GA 1", 10m, 1, 1, 10, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        secondShow.AddTicketType(null, "GA 2", 10m, 1, 1, 10, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        firstShow.AssignMapVersion(firstVersionId);
        secondShow.AssignMapVersion(secondVersionId);
        eventAggregate.SubmitForReview(autoApprove: true, now: BaseDate);
        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();

        var maps = new StubMapVersionReader();
        var map = new VenueMapDto(venueId, $"/api/media/{mediaId}/download", 0, null, 1,
            [new MapSectionDto(Guid.NewGuid(), "GA", 0, null, null, 10, 0, [])]);
        maps.Seed(firstVersionId, map);
        maps.Seed(secondVersionId, map);
        await repository.MaterializeLegacyShowMapAsync(firstShow.Id, map);
        await repository.MaterializeLegacyShowMapAsync(secondShow.Id, map);
        await db.SaveChangesAsync();
        var reader = new PublicCatalogEventReader(repository, maps);

        Assert.True(await reader.IsPublicMapImageAsync(mediaId, venueId));
    }

    [Fact]
    public async Task PublicShowMap_ReturnsNullForUnassignedPublishedShow()
    {
        var (db, repository, media, _) = NewHarness();
        var venueId = Guid.NewGuid();
        db.Venues.Add(Venue.Create("Unassigned Map Hall", null, null, null, null, Organizer, Organization, venueId));
        await db.SaveChangesAsync();
        var (venueMaps, _, sectionId) = await CreateLiveMapAsync(db, venueId);
        var compatibilityVersion = await venueMaps.CreateMapVersionAsync(
            venueId, Organizer, Guid.NewGuid(), Organization);

        var eventAggregate = NewCapacityEvent(venueId, 1, media.AddReadyBanner());
        var show = eventAggregate.Shows[0];
        show.AddTicketType(sectionId, "Unassigned GA", 100m, 20, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        show.AssignMapVersion(compatibilityVersion.VersionId);
        eventAggregate.SubmitForReview(autoApprove: true, now: BaseDate);
        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();

        // Detach the show from its assigned snapshot: the public show map must
        // stay empty instead of falling back to the mutable venue live map.
        show.ClearMapVersion();
        await db.SaveChangesAsync();

        var queries = new PublicEventQueries(repository);
        Assert.Null(await queries.GetPublicShowMapAsync(show.Id, new StubMapVersionReader()));

        show.Cancel(BaseDate.AddHours(2));
        await db.SaveChangesAsync();
        Assert.Null(await queries.GetPublicShowMapAsync(show.Id, new StubMapVersionReader()));

        var online = NewCapacityEvent(venueId, 1, media.AddReadyBanner(), EventMode.Online);
        online.Shows[0].AddTicketType(null, "Online GA", 100m, 20, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        online.SubmitForReview(autoApprove: true, now: BaseDate);
        db.Events.Add(online);
        await db.SaveChangesAsync();
        Assert.Null(await queries.GetPublicShowMapAsync(online.Shows[0].Id, new StubMapVersionReader()));

        var draft = NewCapacityEvent(venueId, 1);
        db.Events.Add(draft);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(
            () => queries.GetPublicShowMapAsync(draft.Shows[0].Id, new StubMapVersionReader()));
    }

    [Fact]
    public async Task PublicMapPredicates_RequireAssignedActiveOfflineShow()
    {
        var (db, _, media, _) = NewHarness();
        var venueId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        db.Venues.Add(Venue.Create("Map Hall", null, null, null, null, Organizer, Organization, venueId));

        var eventAggregate = Event.Create(
            title: "Public map event", description: null, category: null, mode: EventMode.Offline,
            venueId: venueId, bannerMediaId: media.AddReadyBanner(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: BaseDate, endAt: BaseDate.AddDays(2), organizationId: Organization);
        var show = eventAggregate.AddShow(BaseDate.AddHours(1), BaseDate.AddHours(2));
        show.AssignMapVersion(versionId);
        show.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        eventAggregate.SubmitForReview(autoApprove: true, now: BaseDate);
        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();

        var scope = new CatalogMapDefinitionVenueScope(db);
        var showMapRepository = new CatalogRepository(db);
        await showMapRepository.MaterializeLegacyShowMapAsync(show.Id, new VenueMapDto(
            venueId, null, 0, null, 1, [new MapSectionDto(Guid.NewGuid(), "GA", 0, null, null, 10, 0, [])]));
        await db.SaveChangesAsync();
        var publicReader = new PublicCatalogEventReader(new CatalogRepository(db), new StubMapVersionReader());
        Assert.True(await scope.IsVenuePublicAsync(venueId));
        Assert.True(await scope.IsVersionAssignedToPublicShowAsync(versionId));
        Assert.True(await publicReader.IsPublicVenueAsync(venueId));
        Assert.False(await scope.IsVersionAssignedToPublicShowAsync(Guid.NewGuid()));

        show.Cancel(BaseDate.AddHours(2));
        await db.SaveChangesAsync();
        Assert.False(await scope.IsVenuePublicAsync(venueId));
        Assert.False(await scope.IsVersionAssignedToPublicShowAsync(versionId));
        Assert.False(await publicReader.IsPublicVenueAsync(venueId));
    }

    [Fact]
    public async Task MapScope_TwoShowsUsePerShowCapacity_AndIgnoreUnreferencedSection()
    {
        var (db, _, _, _) = NewHarness();
        var venueId = Guid.NewGuid();
        db.Venues.Add(Venue.Create("Capacity hall", null, null, null, null, Organizer, Organization, venueId));
        await db.SaveChangesAsync();

        var (service, _, sectionId) = await CreateLiveMapAsync(db, venueId);
        var ev = NewCapacityEvent(venueId, 2);
        ev.Shows[0].AddTicketType(sectionId, "Show A", 100m, 6, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        ev.Shows[1].AddTicketType(sectionId, "Show B", 100m, 6, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        db.Events.Add(ev);
        await db.SaveChangesAsync();

        var scope = new CatalogMapDefinitionVenueScope(db);
        Assert.Equal(6, await scope.GetMaxTicketTypeCapacityAsync(sectionId));
        Assert.Null(await scope.GetMaxTicketTypeCapacityAsync(Guid.NewGuid()));

        var accepted = await service.SaveVenueMapAsync(
            venueId, LiveMapRequest(sectionId, 6, expectedVersion: 1), Organizer, Organization);
        var error = await Assert.ThrowsAsync<ConflictException>(() => service.SaveVenueMapAsync(
            venueId, LiveMapRequest(sectionId, 5, accepted.Version), Organizer, Organization));
        Assert.Equal(BusinessErrorCodes.Conflict, error.ErrorCode);
    }

    [Fact]
    public async Task MapScope_LegacySameShowTicketsAreSummed()
    {
        var (db, _, _, _) = NewHarness();
        var venueId = Guid.NewGuid();
        db.Venues.Add(Venue.Create("Legacy capacity hall", null, null, null, null, Organizer, Organization, venueId));
        await db.SaveChangesAsync();

        var (service, _, sectionId) = await CreateLiveMapAsync(db, venueId);
        var ev = NewCapacityEvent(venueId, 1);
        ev.Shows[0].AddTicketType(sectionId, "Legacy A", 100m, 6, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        ev.Shows[0].AddTicketType(sectionId, "Legacy B", 100m, 6, 1, 4, null, null,
            BaseDate.AddDays(-1), BaseDate.AddDays(2));
        db.Events.Add(ev);
        await db.SaveChangesAsync();

        var scope = new CatalogMapDefinitionVenueScope(db);
        Assert.Equal(12, await scope.GetMaxTicketTypeCapacityAsync(sectionId));

        var accepted = await service.SaveVenueMapAsync(
            venueId, LiveMapRequest(sectionId, 12, expectedVersion: 1), Organizer, Organization);
        var error = await Assert.ThrowsAsync<ConflictException>(() => service.SaveVenueMapAsync(
            venueId, LiveMapRequest(sectionId, 11, accepted.Version), Organizer, Organization));
        Assert.Equal(BusinessErrorCodes.Conflict, error.ErrorCode);
    }

    [Theory]
    [InlineData("Music", "live-music")]
    [InlineData("Nhạc sống", "live-music")]
    [InlineData("Art", "stage-art")]
    [InlineData("Hội thảo", "workshop")]
    public void LegacyCategoryAliasMapsToCanonicalSlug(string legacy, string expected)
    {
        Assert.True(CategoryCatalog.TryResolveSlug(legacy, out var category));
        Assert.Equal(expected, category.Slug);
    }
}
