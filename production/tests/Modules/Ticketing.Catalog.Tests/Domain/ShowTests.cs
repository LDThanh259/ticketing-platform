using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// Unit tests cho Show entity — state machine (3.2) và invariant thời gian.
/// </summary>
public class ShowTests
{
    private static readonly DateTime EventStart = new(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EventEnd = EventStart.AddDays(30);
    private static readonly Guid EventId = Guid.NewGuid();

    private static Show CreateValidShow() =>
        Show.Create(EventId, EventStart.AddDays(1), EventStart.AddDays(2), EventStart, EventEnd, now: EventStart.AddDays(-40));

    [Fact]
    public void Create_Valid_StatusScheduled()
    {
        var show = CreateValidShow();

        Assert.Equal(ShowStatus.Scheduled, show.Status);
        Assert.Equal(EventId, show.EventId);
        Assert.Empty(show.TicketTypes);
    }

    [Fact]
    public void Create_EndAtBeforeStartAt_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Show.Create(EventId, EventStart.AddDays(2), EventStart.AddDays(1), EventStart, EventEnd, EventStart));
    }

    [Fact]
    public void Create_StartBeforeEventStart_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Show.Create(EventId, EventStart.AddDays(-1), EventStart.AddDays(1), EventStart, EventEnd, EventStart));
    }

    [Fact]
    public void Create_EndAfterEventEnd_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Show.Create(EventId, EventStart.AddDays(1), EventEnd.AddDays(1), EventStart, EventEnd, EventStart));
    }

    [Fact]
    public void AddTicketType_ToCancelledShow_Throws()
    {
        var show = CreateValidShow();
        show.Cancel();

        Assert.Throws<InvalidOperationException>(() =>
            show.AddTicketType(null, "GA", 100m, 50, 1, 10, EventStart, EventEnd, EventStart));
    }

    [Fact]
    public void AddTicketType_Valid_AttachesToCollection()
    {
        var show = CreateValidShow();

        var tt = show.AddTicketType(null, "GA", 100m, 50, 1, 10, EventStart, EventEnd, EventStart);

        Assert.Single(show.TicketTypes);
        Assert.Equal(tt.Id, show.TicketTypes[0].Id);
    }

    [Fact]
    public void Cancel_FromCompleted_Throws()
    {
        var show = CreateValidShow();
        show.MarkOngoing(EventStart.AddDays(1));
        show.MarkCompleted(EventStart.AddDays(2));

        Assert.Throws<InvalidOperationException>(() => show.Cancel(EventStart.AddDays(3)));
    }

    [Fact]
    public void Cancel_FromScheduled_Allowed()
    {
        var show = CreateValidShow();

        show.Cancel();

        Assert.Equal(ShowStatus.Cancelled, show.Status);
    }

    [Fact]
    public void Cancel_FromOngoing_Allowed()
    {
        var show = CreateValidShow();
        show.MarkOngoing(EventStart.AddDays(1));

        show.Cancel();

        Assert.Equal(ShowStatus.Cancelled, show.Status);
    }

    [Fact]
    public void MarkOngoing_FromScheduled_Transitions()
    {
        var show = CreateValidShow();

        show.MarkOngoing(EventStart.AddDays(1));

        Assert.Equal(ShowStatus.Ongoing, show.Status);
    }

    [Fact]
    public void MarkOngoing_FromOngoing_Noop()
    {
        var show = CreateValidShow();
        show.MarkOngoing(EventStart.AddDays(1));

        show.MarkOngoing(EventStart.AddDays(2)); // second call

        Assert.Equal(ShowStatus.Ongoing, show.Status);
    }

    [Fact]
    public void MarkCompleted_FromOngoing_Completes()
    {
        var show = CreateValidShow();
        show.MarkOngoing(EventStart.AddDays(1));

        show.MarkCompleted(EventStart.AddDays(2));

        Assert.Equal(ShowStatus.Completed, show.Status);
    }

    [Fact]
    public void MarkCompleted_IgnoresCancelled()
    {
        var show = CreateValidShow();
        show.Cancel();

        show.MarkCompleted(EventStart.AddDays(2)); // should not throw, just return

        Assert.Equal(ShowStatus.Cancelled, show.Status);
    }
}