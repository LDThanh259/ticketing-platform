using Ticketing.Catalog.Application;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

public sealed class EventTimeZoneTests
{
    private static readonly DateTime StartAt = new(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Event NewEvent(Guid? venueId) => Event.Create("Concert", null, null,
        venueId is null ? EventMode.Online : EventMode.Offline, venueId,
        Guid.NewGuid(), bannerMobileMediaId: null, deliveryMode: null, refundPolicy: null,
        supportContactName: null, supportContactPhone: null, seoKeywords: null,
        bankName: null, bankAccountNumber: null, bankAccountHolder: null, bankBranch: null,
        organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
        organizerId: Guid.NewGuid(), startAt: StartAt, endAt: StartAt.AddHours(3));

    [Theory]
    [InlineData(null, "Asia/Ho_Chi_Minh")]
    [InlineData("  ", "Asia/Ho_Chi_Minh")]
    [InlineData("Asia/Tokyo", "Asia/Tokyo")]
    [InlineData(" Europe/Paris ", "Europe/Paris")]
    [InlineData("UTC", "UTC")]
    public void Resolve_AcceptsIanaIdsAndDefaults(string? input, string expected)
        => Assert.Equal(expected, EventTimeZone.Resolve(input));

    [Theory]
    [InlineData("SE Asia Standard Time")]
    [InlineData("Mars/Olympus")]
    [InlineData("GMT+7")]
    public void Resolve_RejectsWindowsAndUnknownIds(string input)
    {
        Assert.Throws<ArgumentException>(() => EventTimeZone.Resolve(input));
        Assert.False(EventTimeZone.IsValid(input));
    }

    [Fact]
    public void Venue_DefaultsToVietnam_AndUpdateKeepsValueWhenOmitted()
    {
        var venue = Venue.Create("Hall", null, null, null, null);
        Assert.Equal("Asia/Ho_Chi_Minh", venue.TimeZone);

        venue.Update("Hall", null, null, null, null, "Asia/Bangkok");
        venue.Update("Hall renamed", null, null, null, null);

        Assert.Equal("Asia/Bangkok", venue.TimeZone);
        Assert.Equal("Asia/Bangkok", venue.ToDto().TimeZone);
    }

    [Fact]
    public void Event_TimeZoneOverride_SurvivesDuplicateAndAppearsInDtos()
    {
        var ev = NewEvent(null);
        Assert.Equal("Asia/Ho_Chi_Minh", ev.TimeZone);

        ev.SetTimeZone("Asia/Singapore");
        ev.SetTimeZone(null);

        Assert.Equal("Asia/Singapore", ev.TimeZone);
        Assert.Equal("Asia/Singapore", ev.DuplicateDraft().TimeZone);
        Assert.Equal("Asia/Singapore", ev.ToDto().TimeZone);
        Assert.Throws<ArgumentException>(() => ev.SetTimeZone("Nowhere/Here"));
    }
}
