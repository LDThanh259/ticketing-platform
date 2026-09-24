using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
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
        await new CreateTicketTypeCommandHandler(repository, new StubSeatMapReader(), media, NullLogger<CreateTicketTypeCommandHandler>.Instance)
            .HandleAsync(new CreateTicketTypeCommand(
                ShowId: show.Id, OrganizerId: Organizer, SeatMapSectionId: null, Name: "GA",
                Price: 100m, Capacity: 50, MinPerOrder: 1, MaxPerOrder: 4,
                Description: null, ImageMediaId: null,
                SaleStartAt: startAt.AddDays(-1), SaleEndAt: startAt.AddDays(2), OrganizationId: Organization));
        await new SubmitEventCommandHandler(repository, outbox, new Ticketing.Catalog.Options.CatalogOptions(),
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
        Assert.Equal(["Sport", "Both"], result.Items.Select(item => item.Title));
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

        Assert.Equal(["Event 4", "Event 3"], first.Items.Select(item => item.Title));
        Assert.Equal(["Event 2", "Event 1"], second.Items.Select(item => item.Title));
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
