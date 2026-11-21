using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Options;
using Ticketing.Catalog.Tests.Fakes;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

/// <summary>
/// GET /api/catalog/categories — nguồn cho menu danh mục (header): chỉ gồm danh mục
/// có sự kiện công khai, sắp theo SortOrder. Client không hard-code danh sách.
/// </summary>
public sealed class PublicCategoryTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTime BaseDate = new(2030, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private static CatalogDbContext NewDb()
        => new(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-categories-{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task Categories_OnlyIncludeCategoriesWithPublicEvents()
    {
        await using var db = NewDb();
        db.EventCategories.AddRange(
            EventCategory.Create("food", "Ẩm thực", 3),
            EventCategory.Create("sport", "Thể thao", 2),
            EventCategory.Create("live-music", "Nhạc sống", 1));
        db.SaveChanges();

        var repository = new CatalogRepository(db);
        var media = new StubMediaReader();
        await PublishAsync(repository, media, new FakeOutboxRepository(), "Rock Fest", ["sport"]);
        await PublishAsync(repository, media, new FakeOutboxRepository(), "Jazz Night", ["live-music"]);

        var categories = await new PublicEventQueries(repository).GetCategoriesAsync();

        // "Ẩm thực" không có sự kiện nào → không có trên menu.
        Assert.Equal(["live-music", "sport"], categories.Select(category => category.Slug));
    }

    [Fact]
    public async Task Categories_IgnoreCategoriesThatOnlyHaveDraftEvents()
    {
        await using var db = NewDb();
        db.EventCategories.AddRange(
            EventCategory.Create("food", "Ẩm thực", 1),
            EventCategory.Create("sport", "Thể thao", 2));
        db.SaveChanges();

        var repository = new CatalogRepository(db);
        await CreateDraftAsync(repository, new StubMediaReader(), "Nháp chưa duyệt", ["food"]);

        var categories = await new PublicEventQueries(repository).GetCategoriesAsync();

        Assert.Empty(categories);
    }

    [Fact]
    public async Task Categories_FallBackToCatalogWhenTableIsEmpty()
    {
        await using var db = NewDb();

        var categories = await new PublicEventQueries(new CatalogRepository(db)).GetCategoriesAsync();

        Assert.Equal(
            CategoryCatalog.All.Select(category => category.Slug),
            categories.Select(category => category.Slug));
    }

    private static CreateEventCommand NewEvent(StubMediaReader media, string title, IReadOnlyList<string> categories)
        => new(
            Title: title, Description: null, CategorySlugs: categories, Mode: EventMode.Online, VenueId: null,
            BannerMediaId: media.AddReadyBanner(), BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null,
            SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null,
            BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
            OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
            OrganizerId: Organizer, StartAt: BaseDate, EndAt: BaseDate.AddDays(2), OrganizationId: Organization);

    private static Task<Event> CreateDraftAsync(
        CatalogRepository repository, StubMediaReader media, string title, IReadOnlyList<string> categories)
        => new CreateEventCommandHandler(repository, media, NullLogger<CreateEventCommandHandler>.Instance)
            .HandleAsync(NewEvent(media, title, categories));

    /// <summary>Đưa sự kiện lên Published (auto-approve) để category được coi là có event.</summary>
    private static async Task PublishAsync(
        CatalogRepository repository, StubMediaReader media, FakeOutboxRepository outbox,
        string title, IReadOnlyList<string> categories)
    {
        var ev = await CreateDraftAsync(repository, media, title, categories);
        var show = await new CreateShowCommandHandler(repository, NullLogger<CreateShowCommandHandler>.Instance)
            .HandleAsync(new CreateShowCommand(
                ev.Id, Organizer, BaseDate.AddDays(1), BaseDate.AddDays(2), OrganizationId: Organization));
        await new CreateTicketTypeCommandHandler(
            repository, new StubMapVersionReader(), media, NullLogger<CreateTicketTypeCommandHandler>.Instance)
            .HandleAsync(new CreateTicketTypeCommand(
                ShowId: show.Id, OrganizerId: Organizer, SeatMapSectionId: null, Name: "GA",
                Price: 100m, Capacity: 50, MinPerOrder: 1, MaxPerOrder: 4,
                Description: null, ImageMediaId: null,
                SaleStartAt: BaseDate.AddDays(-1), SaleEndAt: BaseDate.AddDays(2), OrganizationId: Organization));
        await new SubmitEventCommandHandler(
            repository, outbox,
            new CatalogOptions { AutoApproveEvents = true },
            new StubMapVersionReader(), StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance)
            .HandleAsync(new SubmitEventCommand(ev.Id, Organizer, Organization));
    }
}