using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Services;
using Xunit;

namespace Ticketing.Catalog.Tests.Infrastructure;

/// <summary>
/// CatalogShowAccessibilityChecker là cổng chặn hold/availability: show phải
/// Scheduled|Ongoing và event phải Published. Đây là truy vấn thật quyết định
/// "được phép bán" — test ở tầng handler chỉ dùng fake nên phải có regression ở đây.
/// </summary>
public sealed class ShowAccessibilityCheckerTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTime Base = new(2030, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ShowStatus.Scheduled, EventStatus.Published, true)]
    [InlineData(ShowStatus.Ongoing, EventStatus.Published, true)]
    [InlineData(ShowStatus.Completed, EventStatus.Published, false)]
    [InlineData(ShowStatus.Cancelled, EventStatus.Published, false)]
    [InlineData(ShowStatus.Scheduled, EventStatus.Draft, false)]
    [InlineData(ShowStatus.Scheduled, EventStatus.Cancelled, false)]
    public async Task IsSubscribable_RequiresOpenShowOnPublishedEvent(
        ShowStatus showStatus, EventStatus eventStatus, bool expected)
    {
        var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-access-{Guid.NewGuid():N}").Options);
        var eventAggregate = Event.Create(
            title: "Event", description: null, category: null, mode: EventMode.Online,
            venueId: null, bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: Base, endAt: Base.AddDays(2), organizationId: Organization);
        var show = eventAggregate.AddShow(Base.AddHours(1), Base.AddHours(2));
        show.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null, Base.AddDays(-1), Base.AddDays(1));

        // Publish first, then close the show: that is the real order a live event
        // reaches Completed/Cancelled, and it is what this gate must stop.
        switch (eventStatus)
        {
            case EventStatus.Published:
                eventAggregate.SubmitForReview(autoApprove: true, now: Base);
                break;
            case EventStatus.Cancelled:
                eventAggregate.Cancel("cancelled by organizer");
                break;
        }

        switch (showStatus)
        {
            case ShowStatus.Ongoing:
                show.MarkOngoing();
                break;
            case ShowStatus.Completed:
                show.MarkOngoing();
                show.MarkCompleted();
                break;
            case ShowStatus.Cancelled:
                show.Cancel();
                break;
        }

        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();

        var checker = new CatalogShowAccessibilityChecker(db);
        Assert.Equal(expected, await checker.IsSubscribableAsync(show.Id));
    }
}
