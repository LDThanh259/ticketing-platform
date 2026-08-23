using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// Unit tests cho Event aggregate — state machine và invariant nghiệp vụ
/// (mục 3.1 và invariant 1,7,8 của plan).
/// </summary>
public class EventTests
{
    private static readonly DateTime StartAt = new(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EndAt = StartAt.AddDays(30);
    private static readonly Guid Organizer = Guid.NewGuid();

    private static Event NewDraftEvent() => Event.Create(
        "Rock Fest", "Desc", "Music", EventMode.Online, venueId: null,
        bannerMediaId: Guid.NewGuid(), organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
        organizerId: Organizer, startAt: StartAt, endAt: EndAt, now: StartAt.AddDays(-40));

    /// <summary>Thêm Show + TicketType GA hợp lệ vào Event để đủ điều kiện publish.</summary>
    private static Event MakePublishable(Event ev)
    {
        var show = ev.AddShow(StartAt.AddDays(1), StartAt.AddDays(2), now: StartAt.AddDays(-40));
        show.AddTicketType(
            seatMapSectionId: null, name: "GA", price: 100m, capacity: 50,
            minPerOrder: 1, maxPerOrder: 10,
            saleStartAt: StartAt.AddDays(-39), saleEndAt: StartAt.AddDays(20), now: StartAt.AddDays(-40));
        return ev;
    }

    [Fact]
    public void Create_OnlineWithoutVenue_StartsAsDraft()
    {
        var ev = NewDraftEvent();

        Assert.Equal(EventStatus.Draft, ev.Status);
        Assert.Equal("Rock Fest", ev.Title);
        Assert.Equal(EventMode.Online, ev.Mode);
        Assert.Null(ev.VenueId);
        Assert.NotNull(ev.BannerMediaId);
        Assert.Equal(Organizer, ev.OrganizerId);
        Assert.Empty(ev.Shows);
    }

    [Fact]
    public void Create_OfflineWithoutVenue_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => Event.Create(
            "Offline event", null, null, EventMode.Offline, venueId: null,
            bannerMediaId: Guid.NewGuid(), organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer,
            startAt: StartAt, endAt: EndAt, now: StartAt));

        Assert.Contains("venue", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Create_OfflineWithVenue_Succeeds()
    {
        var ev = Event.Create(
            "Offline event", null, null, EventMode.Offline, venueId: Guid.NewGuid(),
            bannerMediaId: Guid.NewGuid(), organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer,
            startAt: StartAt, endAt: EndAt, now: StartAt);

        Assert.Equal(EventMode.Offline, ev.Mode);
        Assert.NotNull(ev.VenueId);
    }

    [Fact]
    public void Create_EndAtBeforeStartAt_Throws()
    {
        Assert.Throws<ArgumentException>(() => Event.Create(
            "Bad window", null, null, EventMode.Online, null,
            Guid.NewGuid(), null, null, null, Organizer, startAt: EndAt, endAt: StartAt, now: StartAt));
    }

    [Fact]
    public void Create_EmptyTitle_Throws()
    {
        Assert.Throws<ArgumentException>(() => Event.Create(
            "   ", null, null, EventMode.Online, null,
            Guid.NewGuid(), null, null, null, Organizer, StartAt, EndAt, StartAt));
    }

    [Fact]
    public void UpdateDetails_InDraft_UpdatesFields()
    {
        var ev = NewDraftEvent();
        var newBanner = Guid.NewGuid();

        ev.UpdateDetails(
            "Renamed", "New desc", "NewCat", EventMode.Online, null, newBanner,
            null, null, null,
            StartAt, EndAt, now: StartAt.AddDays(-39));

        Assert.Equal("Renamed", ev.Title);
        Assert.Equal(newBanner, ev.BannerMediaId);
        Assert.Equal("NewCat", ev.Category);
    }

    [Fact]
    public void UpdateDetails_AfterPublished_Throws()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));
        Assert.Equal(EventStatus.Published, ev.Status);

        Assert.Throws<InvalidOperationException>(() => ev.UpdateDetails(
            "X", null, null, EventMode.Online, null, Guid.NewGuid(), null, null, null, StartAt, EndAt, StartAt));
    }

    [Fact]
    public void AddShow_OutsideEventWindow_Throws()
    {
        var ev = NewDraftEvent();

        Assert.Throws<ArgumentException>(() =>
            ev.AddShow(StartAt.AddDays(-1), StartAt.AddDays(1), now: StartAt));
        Assert.Throws<ArgumentException>(() =>
            ev.AddShow(StartAt.AddDays(1), EndAt.AddDays(1), now: StartAt));
    }

    [Fact]
    public void AddShow_Valid_AddsToCollection()
    {
        var ev = NewDraftEvent();

        var show = ev.AddShow(StartAt.AddDays(1), StartAt.AddDays(2), now: StartAt.AddDays(-40));

        Assert.Single(ev.Shows);
        Assert.Equal(show.Id, ev.Shows[0].Id);
    }

    // ============ SubmitForReview (invariant 7 + 8 + điều kiện publish) ============

    [Fact]
    public void SubmitForReview_WithoutBanner_Throws()
    {
        var ev = Event.Create(
            "No banner", null, null, EventMode.Online, null, bannerMediaId: null,
            organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            Organizer, StartAt, EndAt, StartAt);
        var show = ev.AddShow(StartAt.AddDays(1), StartAt.AddDays(2), StartAt);
        show.AddTicketType(null, "GA", 10m, 10, 1, 5, StartAt, EndAt, StartAt);

        var ex = Assert.Throws<InvalidOperationException>(() => ev.SubmitForReview(now: StartAt));

        Assert.Contains("banner", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EventStatus.Draft, ev.Status);
    }

    [Fact]
    public void SubmitForReview_WithoutShows_Throws()
    {
        var ev = NewDraftEvent();

        var ex = Assert.Throws<InvalidOperationException>(() => ev.SubmitForReview(now: StartAt.AddDays(-39)));

        Assert.Contains("show", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SubmitForReview_ShowWithoutTicketType_Throws()
    {
        var ev = NewDraftEvent();
        ev.AddShow(StartAt.AddDays(1), StartAt.AddDays(2), StartAt.AddDays(-40));

        Assert.Throws<InvalidOperationException>(() => ev.SubmitForReview(now: StartAt.AddDays(-39)));
    }

    [Fact]
    public void SubmitForReview_ZeroCapacityTicketType_Throws()
    {
        var ev = NewDraftEvent();
        var show = ev.AddShow(StartAt.AddDays(1), StartAt.AddDays(2), StartAt.AddDays(-40));
        show.AddTicketType(null, "GA", 10m, capacity: 0, 1, 5, StartAt, EndAt, StartAt.AddDays(-40));

        var ex = Assert.Throws<InvalidOperationException>(() => ev.SubmitForReview(now: StartAt.AddDays(-39)));

        Assert.Contains("capacity", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SubmitForReview_Valid_AutoApprovePublishes()
    {
        var ev = MakePublishable(NewDraftEvent());

        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));

        Assert.Equal(EventStatus.Published, ev.Status);
        Assert.NotNull(ev.ApprovedAt);
    }

    [Fact]
    public void SubmitForReview_ManualReview_StaysPendingReview()
    {
        var ev = MakePublishable(NewDraftEvent());

        ev.SubmitForReview(autoApprove: false, now: StartAt.AddDays(-39));

        Assert.Equal(EventStatus.PendingReview, ev.Status);
        Assert.Null(ev.ApprovedAt);
    }

    [Fact]
    public void SubmitForReview_WhenNotDraft_Throws()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));

        Assert.Throws<InvalidOperationException>(() => ev.SubmitForReview(now: StartAt.AddDays(-38)));
    }

    // ============ Approve / Cancel / MarkCompleted (state machine 3.1) ============

    [Fact]
    public void Approve_FromPendingReview_PublishesAndSetsApprovedAt()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: false, now: StartAt.AddDays(-39));

        ev.Approve(now: StartAt.AddDays(-38));

        Assert.Equal(EventStatus.Published, ev.Status);
        Assert.NotNull(ev.ApprovedAt);
    }

    [Fact]
    public void Approve_FromCompleted_Throws()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));
        ev.MarkCompleted(now: StartAt.AddDays(-38));

        Assert.Throws<InvalidOperationException>(() => ev.Approve(now: StartAt.AddDays(-37)));
    }

    [Fact]
    public void Cancel_FromDraft_Allowed()
    {
        var ev = NewDraftEvent();

        ev.Cancel("Change of plans", now: StartAt);

        Assert.Equal(EventStatus.Cancelled, ev.Status);
        Assert.Equal("Change of plans", ev.CancelReason);
    }

    [Fact]
    public void Cancel_FromPublished_Allowed()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));

        ev.Cancel("Weather", now: StartAt.AddDays(-38));

        Assert.Equal(EventStatus.Cancelled, ev.Status);
    }

    [Fact]
    public void Cancel_FromCompleted_Throws()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));
        ev.MarkCompleted(now: StartAt.AddDays(-38));

        Assert.Throws<InvalidOperationException>(() => ev.Cancel("Late", now: StartAt.AddDays(-37)));
    }

    [Fact]
    public void MarkCompleted_FromPublished_Completes()
    {
        var ev = MakePublishable(NewDraftEvent());
        ev.SubmitForReview(autoApprove: true, now: StartAt.AddDays(-39));

        ev.MarkCompleted(now: StartAt.AddDays(-38));

        Assert.Equal(EventStatus.Completed, ev.Status);
    }

    [Fact]
    public void MarkCompleted_FromDraft_Throws()
    {
        var ev = NewDraftEvent();

        Assert.Throws<InvalidOperationException>(() => ev.MarkCompleted(now: StartAt));
    }
}
