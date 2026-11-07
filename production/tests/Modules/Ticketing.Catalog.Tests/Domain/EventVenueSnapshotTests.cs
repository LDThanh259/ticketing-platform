using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

public sealed class EventVenueSnapshotTests
{
    private static readonly DateTime StartAt = new(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EndAt = StartAt.AddDays(30);
    private static readonly Guid Organizer = Guid.NewGuid();

    [Fact]
    public void VenueSnapshot_PreservesAddressOnEditAndDuplication_AndChangesOnlyWithVenue()
    {
        var venue = Venue.Create("Original Hall", "Old province", null, null, "Old address");
        var ev = Event.Create("Concert", null, null, EventMode.Offline, venue.Id,
            Guid.NewGuid(), bannerMobileMediaId: null, deliveryMode: null, refundPolicy: null,
            supportContactName: null, supportContactPhone: null, seoKeywords: null,
            bankName: null, bankAccountNumber: null, bankAccountHolder: null, bankBranch: null,
            organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: StartAt, endAt: EndAt);
        ev.CaptureVenueDetails(venue);
        venue.Update("Renamed Hall", "New province", null, null, "New address");
        ev.UpdateDetails("Updated concert", null, null, EventMode.Offline, venue.Id,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            StartAt, EndAt);
        ev.CaptureVenueDetails(venue);
        Assert.Equal("Original Hall", ev.VenueName);
        Assert.Equal("Old address", ev.VenueAddressDetail);
        Assert.Equal("Original Hall", ev.DuplicateDraft().VenueName);

        var nextVenue = Venue.Create("Next Hall", null, null, null, "Next address");
        ev.UpdateDetails("Concert", null, null, EventMode.Offline, nextVenue.Id,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            StartAt, EndAt);
        ev.CaptureVenueDetails(nextVenue);
        Assert.Equal("Next Hall", ev.VenueName);
        Assert.Null(ev.VenueProvince);

        ev.UpdateDetails("Concert", null, null, EventMode.Online, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            StartAt, EndAt);
        Assert.Null(ev.VenueName);
        Assert.Null(ev.VenueAddressDetail);
    }

}
