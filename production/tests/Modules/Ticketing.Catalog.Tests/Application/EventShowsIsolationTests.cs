using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

public sealed class EventShowsIsolationTests
{
    [Fact]
    public void AddShow_DoesNotShareShowsBetweenEvents()
    {
        var startAt = new DateTime(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var endAt = startAt.AddDays(30);
        var first = CreateEvent(startAt, endAt);
        var second = CreateEvent(startAt, endAt);

        first.AddShow(startAt.AddDays(1), startAt.AddDays(2), startAt);

        Assert.Single(first.Shows);
        Assert.Empty(second.Shows);
    }

    private static Event CreateEvent(DateTime startAt, DateTime endAt) => Event.Create(
        title: "Event",
        description: null,
        category: null,
        mode: EventMode.Online,
        venueId: null,
        bannerMediaId: Guid.NewGuid(),
        bannerMobileMediaId: null,
        deliveryMode: null,
        refundPolicy: null,
        supportContactName: null,
        supportContactPhone: null,
        seoKeywords: null,
        bankName: null,
        bankAccountNumber: null,
        bankAccountHolder: null,
        bankBranch: null,
        organizerName: null,
        organizerInfo: null,
        organizerLogoMediaId: null,
        organizerId: Guid.NewGuid(),
        startAt: startAt,
        endAt: endAt,
        now: startAt);
}
