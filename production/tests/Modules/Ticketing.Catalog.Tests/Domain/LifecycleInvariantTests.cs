using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// Invariant vòng đời: suất chỉ kết thúc từ Ongoing, event chỉ hoàn tất khi mọi suất
/// đã terminal. Trước đây Show.MarkCompleted nhảy thẳng từ Scheduled và
/// Event.MarkCompleted không xét con — aggregate biểu diễn được trạng thái vô lý.
/// </summary>
public sealed class LifecycleInvariantTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTime Base = new(2030, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Show_MarkCompleted_FromScheduled_StaysScheduled()
    {
        var (_, show) = NewEventWithShow();

        show.MarkCompleted();

        Assert.Equal(ShowStatus.Scheduled, show.Status);
    }

    [Fact]
    public void Show_MarkCompleted_FromCancelled_StaysCancelled()
    {
        var (_, show) = NewEventWithShow();
        show.Cancel();

        show.MarkCompleted();

        Assert.Equal(ShowStatus.Cancelled, show.Status);
    }

    [Fact]
    public void Show_MarkCompleted_FromOngoing_Completes()
    {
        var (_, show) = NewEventWithShow();
        show.MarkOngoing();

        show.MarkCompleted();

        Assert.Equal(ShowStatus.Completed, show.Status);
    }

    [Fact]
    public void Event_MarkCompleted_WithOpenShow_Throws()
    {
        var (eventAggregate, show) = NewEventWithShow(publish: true);

        Assert.Throws<InvalidOperationException>(() => eventAggregate.MarkCompleted());
        Assert.Equal(EventStatus.Published, eventAggregate.Status);

        show.MarkOngoing();
        show.MarkCompleted();
        eventAggregate.MarkCompleted();
        Assert.Equal(EventStatus.Completed, eventAggregate.Status);
    }

    [Fact]
    public void Event_MarkCompleted_AllShowsCancelled_Completes()
    {
        var (eventAggregate, show) = NewEventWithShow(publish: true);
        show.Cancel();

        eventAggregate.MarkCompleted();

        Assert.Equal(EventStatus.Completed, eventAggregate.Status);
    }

    [Fact]
    public void Event_Approve_AfterAllShowsCancelled_Throws()
    {
        var (eventAggregate, show) = NewEventWithShow();
        eventAggregate.SubmitForReview(autoApprove: false, now: Base);
        show.Cancel();

        Assert.Throws<InvalidOperationException>(() => eventAggregate.Approve());
        Assert.Equal(EventStatus.PendingReview, eventAggregate.Status);
    }

    [Fact]
    public void Event_Approve_WithOneActiveShow_Publishes()
    {
        var (eventAggregate, show) = NewEventWithShow();
        var other = eventAggregate.AddShow(Base.AddHours(3), Base.AddHours(4));
        other.AddTicketType(null, "GA 2", 100m, 10, 1, 4, null, null, Base.AddDays(-1), Base.AddDays(1));
        eventAggregate.SubmitForReview(autoApprove: false, now: Base);
        show.Cancel();

        eventAggregate.Approve();

        Assert.Equal(EventStatus.Published, eventAggregate.Status);
    }

    private static (Event EventAggregate, Show Show) NewEventWithShow(bool publish = false)
    {
        var eventAggregate = Event.Create(
            title: "Event", description: null, category: null, mode: EventMode.Online,
            venueId: null, bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: Base, endAt: Base.AddDays(2), organizationId: Organization);
        var show = eventAggregate.AddShow(Base.AddHours(1), Base.AddHours(2));
        show.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null, Base.AddDays(-1), Base.AddDays(1));
        if (publish) eventAggregate.SubmitForReview(autoApprove: true, now: Base);
        return (eventAggregate, show);
    }
}
