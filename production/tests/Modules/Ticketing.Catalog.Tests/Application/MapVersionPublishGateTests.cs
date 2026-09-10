using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

public sealed class MapVersionPublishGateTests
{
    [Fact]
    public void OfflineEventWithoutMapVersion_CannotPublish()
    {
        var eventAggregate = Event.Create(
            "Offline", null, null, EventMode.Offline, Guid.NewGuid(), Guid.NewGuid(), null,
            null, null, null, null, null, null, null, null, null, null, null, null,
            Guid.NewGuid(), DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(2));
        var show = eventAggregate.AddShow(DateTime.UtcNow, DateTime.UtcNow.AddHours(1));
        show.AddTicketType(null, "GA", 1, 1, 1, 1, null, null,
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddDays(1));

        var error = Assert.Throws<InvalidOperationException>(() => eventAggregate.SubmitForReview());

        Assert.Contains("map version", error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
