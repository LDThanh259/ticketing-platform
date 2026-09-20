using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

public sealed class EventSanitizerTests
{
    private static readonly DateTime StartAt = new(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EndAt = StartAt.AddDays(30);

    [Fact]
    public void Create_RemovesStoredXssPayload()
    {
        var eventAggregate = CreateEvent("<p>Safe</p><script>alert(1)</script><img src=x onerror=alert(2)><a href=\"javascript:alert(3)\">link</a><svg><script>alert(4)</script></svg><iframe src=\"https://evil.test\"></iframe><object data=\"https://evil.test\"></object>");

        Assert.Equal("<p>Safe</p><a>link</a>", eventAggregate.Description);
    }

    [Fact]
    public void UpdateDetails_RemovesStoredXssPayload()
    {
        var eventAggregate = CreateEvent("initial");

        eventAggregate.UpdateDetails(
            "Event",
            "<p>Updated</p><div onclick=\"alert(1)\">text</div><a href=\"data:text/html,pwned\">bad</a>",
            null,
            EventMode.Online,
            null,
            Guid.NewGuid(),
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            StartAt,
            EndAt,
            StartAt);

        Assert.Equal("<p>Updated</p><div>text</div><a>bad</a>", eventAggregate.Description);
    }

    [Fact]
    public async Task PersistedDescription_RemainsSafeInPublicDto()
    {
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-sanitizer-{Guid.NewGuid():N}")
            .Options);
        var eventAggregate = CreateEvent("<p>Safe</p><script>alert(1)</script><a href=\"javascript:alert(2)\">link</a>");

        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();
        var persisted = await db.Events.SingleAsync();
        var publicDto = persisted.ToPublicDto();

        Assert.Equal("<p>Safe</p><a>link</a>", persisted.Description);
        Assert.Equal(persisted.Description, publicDto.Description);
        Assert.DoesNotContain("<script", publicDto.Description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", publicDto.Description, StringComparison.OrdinalIgnoreCase);
    }

    private static Event CreateEvent(string description) => Event.Create(
        title: "Event",
        description: description,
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
        startAt: StartAt,
        endAt: EndAt,
        now: StartAt);
}
