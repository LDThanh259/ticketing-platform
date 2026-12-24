using Ticketing.Api.Controllers;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OrganizerEventReadinessTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static TicketTypeDto Type(TicketSalesMode mode = TicketSalesMode.GeneralAdmission,
        TicketTypeStatus status = TicketTypeStatus.OnSale, int capacity = 100, int saleEndDays = 5) => new()
    {
        Id = Guid.NewGuid(), Name = "Vé", SalesMode = mode, Status = status, Capacity = capacity,
        SaleStartAt = Now.AddDays(-1), SaleEndAt = Now.AddDays(saleEndDays),
    };

    private static ShowDto Show(Guid? map, ShowStatus status = ShowStatus.Scheduled, params TicketTypeDto[] types) => new()
    {
        Id = Guid.NewGuid(), StartAt = Now.AddDays(10), EndAt = Now.AddDays(10).AddHours(2), Status = status,
        MapVersionId = map, TicketTypes = [.. types],
    };

    private static EventDto Event(EventStatus status, EventMode mode, params ShowDto[] shows) => new()
    {
        Id = Guid.NewGuid(), Title = "Đêm nhạc", Status = status, Mode = mode, Shows = [.. shows],
    };

    [Fact]
    public void OfflineMappedEvent_ListsEveryItem_AndCountsShowsMissingTheMap()
    {
        var e = Event(EventStatus.Published, EventMode.Offline,
            Show(Guid.NewGuid(), types: Type(TicketSalesMode.Mapped)),
            Show(null, types: Type(TicketSalesMode.Mapped)),
            Show(null, ShowStatus.Cancelled, Type(TicketSalesMode.Mapped)));

        var items = OrganizerEventAnalyticsController.BuildReadiness(e, Now, (ActiveGates: 2, AssignedStaff: 0));

        Assert.Equal(["published", "ticketsOnSale", "seatMap", "gates", "staff"], items.Select(i => i.Key));
        var map = items.Single(i => i.Key == "seatMap");
        Assert.False(map.Done);
        Assert.Equal((1, 2), (map.Count, map.Total)); // suất đã hủy không tính
        Assert.True(items.Single(i => i.Key == "gates").Done);
        Assert.False(items.Single(i => i.Key == "staff").Done);
    }

    [Fact]
    public void OnlineGeneralAdmissionEvent_SkipsSeatMapAndAdmission_AndNeedsASellableType()
    {
        var e = Event(EventStatus.Draft, EventMode.Online,
            Show(null, types: [Type(status: TicketTypeStatus.Closed), Type(capacity: 0), Type(saleEndDays: -1)]));

        var items = OrganizerEventAnalyticsController.BuildReadiness(e, Now, null);

        Assert.Equal(["published", "ticketsOnSale"], items.Select(i => i.Key));
        Assert.All(items, item => Assert.False(item.Done));
    }
}
