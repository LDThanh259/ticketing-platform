using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Enums;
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
    private static readonly DateTime BaseDate = new(2030, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private static (CatalogDbContext Db, CatalogRepository Repository, StubMediaReader Media, FakeOutboxRepository Outbox) NewHarness()
    {
        var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-search-{Guid.NewGuid():N}").Options);
        return (db, new CatalogRepository(db), new StubMediaReader(), new FakeOutboxRepository());
    }

    /// <summary>Publish 1 event theo flow chuẩn; trả về start date đã seed.</summary>
    private static async Task PublishEventAsync(
        CatalogRepository repository, StubMediaReader media, FakeOutboxRepository outbox,
        string title, string category, DateTime startAt)
    {
        var ev = await new CreateEventCommandHandler(repository, media, NullLogger<CreateEventCommandHandler>.Instance)            .HandleAsync(new CreateEventCommand(
                Title: title, Description: null, Category: category, Mode: EventMode.Online, VenueId: null,
                BannerMediaId: media.AddReadyBanner(), BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null,
                SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null,
                BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
                OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
                OrganizerId: Organizer, StartAt: startAt, EndAt: startAt.AddDays(2)));
        var show = await new CreateShowCommandHandler(repository, NullLogger<CreateShowCommandHandler>.Instance)
            .HandleAsync(new CreateShowCommand(ev.Id, Organizer, startAt.AddDays(1), startAt.AddDays(2)));
        await new CreateTicketTypeCommandHandler(repository, new StubSeatMapReader(), media, NullLogger<CreateTicketTypeCommandHandler>.Instance)
            .HandleAsync(new CreateTicketTypeCommand(
                ShowId: show.Id, OrganizerId: Organizer, SeatMapSectionId: null, Name: "GA",
                Price: 100m, Capacity: 50, MinPerOrder: 1, MaxPerOrder: 4,
                Description: null, ImageMediaId: null,
                SaleStartAt: startAt.AddDays(-1), SaleEndAt: startAt.AddDays(2)));
        await new SubmitEventCommandHandler(repository, outbox, new Ticketing.Catalog.Options.CatalogOptions(),
            NullLogger<SubmitEventCommandHandler>.Instance)
            .HandleAsync(new SubmitEventCommand(ev.Id, Organizer));
    }

    [Fact]
    public async Task Search_ReturnsRequestedPage_WithTotalCount()
    {
        var (db, repository, media, outbox) = NewHarness();
        for (var i = 0; i < 5; i++)
        {
            await PublishEventAsync(repository, media, outbox, $"Rock Fest {i}", "Music", BaseDate.AddDays(i));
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
        await PublishEventAsync(repository, media, outbox, "Rock Concert", "Music", BaseDate);
        await PublishEventAsync(repository, media, outbox, "Jazz Night", "Music", BaseDate.AddDays(1));
        await PublishEventAsync(repository, media, outbox, "Rock Fest", "Sport", BaseDate.AddDays(2));

        var byTitle = await repository.SearchPublicEventsAsync(new PublicEventFilter { Q = "rock", PageSize = 50 });
        Assert.Equal(2, byTitle.TotalCount);
        Assert.All(byTitle.Items, e => Assert.Contains("Rock", e.Title));

        var byCategory = await repository.SearchPublicEventsAsync(new PublicEventFilter { Category = "sport", PageSize = 50 });
        Assert.Equal(1, byCategory.TotalCount);
        Assert.Equal("Rock Fest", byCategory.Items[0].Title);
    }

    [Fact]
    public async Task Search_FiltersByDateRange()
    {
        var (db, repository, media, outbox) = NewHarness();
        await PublishEventAsync(repository, media, outbox, "Early Event", "Music", BaseDate);
        await PublishEventAsync(repository, media, outbox, "Late Event", "Music", BaseDate.AddDays(10));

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
        await PublishEventAsync(repository, media, outbox, "Boundary Event", "Music", BaseDate.AddDays(10));

        var result = await repository.SearchPublicEventsAsync(new PublicEventFilter
        {
            To = BaseDate.AddDays(10),
            PageSize = 50
        });

        Assert.Equal(1, result.TotalCount);
        Assert.Equal("Boundary Event", result.Items[0].Title);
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
}
