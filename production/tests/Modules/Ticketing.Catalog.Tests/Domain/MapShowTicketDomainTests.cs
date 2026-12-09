using Ticketing.Catalog.Application;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Contracts.MapDefinition;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

public sealed class MapShowTicketDomainTests
{
    [Theory]
    [InlineData(0, 27, true)]
    [InlineData(27, 27, true)]
    [InlineData(26, 27, false)]
    [InlineData(0, 0, false)]
    public void GaCapacityValidation_UsesTicketQuantityAndOptionalPositiveLimit(int limit, int quantity, bool valid)
    {
        var sectionId = Guid.NewGuid();
        var map = new VenueMapDto(Guid.NewGuid(), null, 0, null, 1,
            [new MapSectionDto(sectionId, "GA", 0, null, null, limit, 0, [])]);

        Assert.Equal(valid, map.IsTicketCapacityValid(sectionId, quantity));
        Assert.Equal(valid, map.AreShowTicketAllocationsValid([new ShowTicketAllocation(sectionId, quantity)]));
        Assert.False(map.IsTicketCapacityValid(sectionId, quantity, [Guid.NewGuid()]));
    }

    [Fact]
    public void GaAllocationValidation_PreservesCombinedPositiveLimit()
    {
        var sectionId = Guid.NewGuid();
        var map = new VenueMapDto(Guid.NewGuid(), null, 0, null, 1,
            [new MapSectionDto(sectionId, "GA", 0, null, null, 50, 0, [])]);
        Assert.False(map.AreShowTicketAllocationsValid([
            new ShowTicketAllocation(sectionId, 27), new ShowTicketAllocation(sectionId, 27)]));
    }

    private static readonly DateTime EventStart = DateTime.UtcNow.AddDays(10);
    private static readonly DateTime EventEnd = DateTime.UtcNow.AddDays(20);

    // =========================================================================
    // 1. EventDraft Tests
    // =========================================================================

    [Fact]
    public void EventDraft_Create_ValidInputs_InitializesRevisionAndTimestamps()
    {
        var eventId = Guid.NewGuid();
        var venueId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var json = "{\"selectedShowId\":null,\"shows\":{}}";

        var draft = EventDraft.Create(eventId, venueId, json, userId, schemaVersion: 1);

        Assert.Equal(eventId, draft.EventId);
        Assert.Equal(venueId, draft.VenueId);
        Assert.Equal(userId, draft.UpdatedBy);
        Assert.Equal(1, draft.Revision);
        Assert.Equal(1, draft.SchemaVersion);
        Assert.Equal(json, draft.DraftJson);
        Assert.True(draft.CreatedAt <= DateTime.UtcNow);
        Assert.Equal(draft.CreatedAt, draft.UpdatedAt);
    }

    [Fact]
    public void EventDraft_Create_Exceeding5MB_ThrowsArgumentOutOfRangeException()
    {
        var eventId = Guid.NewGuid();
        var venueId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var oversizedJson = new string('A', EventDraft.MaxDraftBytes + 10);

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            EventDraft.Create(eventId, venueId, oversizedJson, userId));

        Assert.Contains("vượt giới hạn", ex.Message);
    }

    [Fact]
    public void EventDraft_Update_ExpectedRevisionMatch_IncrementsRevisionAndUpdatesTimestamps()
    {
        var draft = EventDraft.Create(Guid.NewGuid(), Guid.NewGuid(), "{}", Guid.NewGuid());
        var newUserId = Guid.NewGuid();
        var newJson = "{\"selectedShowId\":\"xyz\"}";

        draft.Update(newJson, newUserId, expectedRevision: 1, schemaVersion: 2);

        Assert.Equal(2, draft.Revision);
        Assert.Equal(2, draft.SchemaVersion);
        Assert.Equal(newJson, draft.DraftJson);
        Assert.Equal(newUserId, draft.UpdatedBy);
    }

    [Fact]
    public void EventDraft_Update_RevisionMismatch_ThrowsInvalidOperationException()
    {
        var draft = EventDraft.Create(Guid.NewGuid(), Guid.NewGuid(), "{}", Guid.NewGuid());

        var ex = Assert.Throws<InvalidOperationException>(() =>
            draft.Update("{\"next\":1}", Guid.NewGuid(), expectedRevision: 99));

        Assert.Contains("Draft revision conflict", ex.Message);
    }

    // =========================================================================
    // 2. Show Tests: UpdateSchedule, ConfigRevision, RemoveTicketType
    // =========================================================================

    [Fact]
    public void Show_Create_InitializesConfigRevisionToOne()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);

        Assert.Equal(1, show.ConfigRevision);
        Assert.Equal(ShowStatus.Scheduled, show.Status);
    }

    [Fact]
    public void Show_UpdateSchedule_ValidTimes_UpdatesStartAndEndAt()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);
        var newStart = EventStart.AddHours(2);
        var newEnd = EventStart.AddHours(5);

        show.UpdateSchedule(newStart, newEnd, EventStart, EventEnd);

        Assert.Equal(newStart, show.StartAt);
        Assert.Equal(newEnd, show.EndAt);
    }

    [Fact]
    public void Show_UpdateSchedule_EndAtBeforeStartAt_ThrowsArgumentException()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);

        Assert.Throws<ArgumentException>(() =>
            show.UpdateSchedule(EventStart.AddHours(5), EventStart.AddHours(2), EventStart, EventEnd));
    }

    [Fact]
    public void Show_UpdateSchedule_OutsideEventWindow_ThrowsArgumentException()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);

        Assert.Throws<ArgumentException>(() =>
            show.UpdateSchedule(EventStart.AddHours(-1), EventStart.AddHours(2), EventStart, EventEnd));
    }

    [Fact]
    public void Show_IncrementConfigRevision_IncrementsMonotonically()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);

        show.IncrementConfigRevision();
        Assert.Equal(2, show.ConfigRevision);

        show.IncrementConfigRevision();
        Assert.Equal(3, show.ConfigRevision);
    }

    [Fact]
    public void Show_RemoveTicketType_ScheduledTicket_RemovesFromList()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);
        var ticket = show.AddTicketType(null, "VIP", 100m, 50, 1, 5, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        Assert.Single(show.TicketTypes);

        show.RemoveTicketType(ticket.Id);

        Assert.Empty(show.TicketTypes);
    }

    // =========================================================================
    // 3. TicketType Tests: SalesMode, PlannedCapacity, ConfigureSalesMode
    // =========================================================================

    [Fact]
    public void TicketType_Create_ExplicitUnconfigured_PreservesPlannedCapacity()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1), salesMode: TicketSalesMode.Unconfigured, plannedCapacity: 120);

        Assert.Equal(TicketSalesMode.Unconfigured, ticket.SalesMode);
        Assert.Null(ticket.SeatMapSectionId);
        Assert.Equal(100, ticket.Capacity);
        Assert.Equal(120, ticket.PlannedCapacity);
    }

    [Fact]
    public void TicketType_Create_WithSection_InfersMapped()
    {
        var sectionId = Guid.NewGuid();
        var ticket = TicketType.Create(Guid.NewGuid(), sectionId, "VIP", 200m, 30, 1, 2, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        Assert.Equal(TicketSalesMode.Mapped, ticket.SalesMode);
        Assert.Equal(sectionId, ticket.SeatMapSectionId);
        Assert.Equal(30, ticket.PlannedCapacity);
    }

    [Fact]
    public void TicketType_ConfigureSalesMode_MappedWithoutSection_ThrowsArgumentException()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        Assert.Throws<ArgumentException>(() =>
            ticket.ConfigureSalesMode(TicketSalesMode.Mapped, null));
    }

    [Fact]
    public void TicketType_ConfigureSalesMode_GeneralAdmissionWithSection_ThrowsArgumentException()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        Assert.Throws<ArgumentException>(() =>
            ticket.ConfigureSalesMode(TicketSalesMode.GeneralAdmission, Guid.NewGuid()));
    }

    [Fact]
    public void TicketType_ConfigureSalesMode_SwitchAwayFromMapped_ClearsAllocations()
    {
        var sectionId = Guid.NewGuid();
        var ticket = TicketType.Create(Guid.NewGuid(), sectionId, "VIP", 200m, 2, 1, 2, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        var seatId1 = Guid.NewGuid();
        var seatId2 = Guid.NewGuid();
        ticket.ReplaceSeatAllocations(new[] { seatId1, seatId2 });
        Assert.Equal(2, ticket.SeatAllocations.Count);

        // Switch to GA
        ticket.ConfigureSalesMode(TicketSalesMode.GeneralAdmission, null);

        Assert.Equal(TicketSalesMode.GeneralAdmission, ticket.SalesMode);
        Assert.Null(ticket.SeatMapSectionId);
        Assert.Empty(ticket.SeatAllocations);
    }

    [Fact]
    public void TicketType_SetCapacityFromSeatedMap_ValidCount_UpdatesCapacityAndBumpsRevision()
    {
        var sectionId = Guid.NewGuid();
        var ticket = TicketType.Create(Guid.NewGuid(), sectionId, "VIP", 200m, 50, 1, 2, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));
        var initialRevision = ticket.Revision;

        ticket.SetCapacityFromSeatedMap(48);

        Assert.Equal(48, ticket.Capacity);
        Assert.Equal(initialRevision + 1, ticket.Revision);
    }

    [Fact]
    public void TicketType_SetCapacityFromSeatedMap_NotMapped_ThrowsInvalidOperationException()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        Assert.Throws<InvalidOperationException>(() =>
            ticket.SetCapacityFromSeatedMap(48));
    }

    [Fact]
    public void TicketType_Create_InvalidSalesMode_ThrowsArgumentException()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            TicketType.Create(Guid.NewGuid(), null, "Invalid", 50m, 100, 1, 4, null, null,
                EventStart.AddDays(-1), EventStart.AddHours(1), salesMode: (TicketSalesMode)99));

        Assert.Contains("Invalid ticket sales mode", ex.Message);
    }

    [Fact]
    public void TicketType_ConfigureSalesMode_InvalidSalesMode_ThrowsArgumentException()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        var ex = Assert.Throws<ArgumentException>(() =>
            ticket.ConfigureSalesMode((TicketSalesMode)99, null));

        Assert.Contains("Invalid ticket sales mode", ex.Message);
    }

    [Fact]
    public void TicketType_SetPlannedCapacity_ValidValue_UpdatesPlannedCapacityAndBumpsRevision()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1), plannedCapacity: 100);
        var initialRevision = ticket.Revision;

        ticket.SetPlannedCapacity(150);

        Assert.Equal(150, ticket.PlannedCapacity);
        Assert.Equal(initialRevision + 1, ticket.Revision);
    }

    [Fact]
    public void TicketType_SetPlannedCapacity_Negative_ThrowsArgumentException()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        Assert.Throws<ArgumentException>(() =>
            ticket.SetPlannedCapacity(-5));
    }

    [Fact]
    public void TicketType_SetPlannedCapacity_ClosedTicket_ThrowsInvalidOperationException()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));
        ticket.Close();

        Assert.Throws<InvalidOperationException>(() =>
            ticket.SetPlannedCapacity(200));
    }

    // =========================================================================
    // 4. Event Tests: SubmitForReview blocks Unconfigured tickets
    // =========================================================================

    [Fact]
    public void TicketType_Create_DefaultSalesMode_SetsGeneralAdmissionWhenNoSection()
    {
        var ticket = TicketType.Create(
            Guid.NewGuid(),
            seatMapSectionId: null,
            name: "Standard GA",
            price: 50m,
            capacity: 100,
            minPerOrder: 1,
            maxPerOrder: 4,
            description: null,
            imageMediaId: null,
            saleStartAt: EventStart.AddDays(-1),
            saleEndAt: EventStart.AddHours(1));

        Assert.Equal(TicketSalesMode.GeneralAdmission, ticket.SalesMode);
        Assert.Null(ticket.SeatMapSectionId);
    }

    [Fact]
    public void TicketType_Create_ExplicitUnconfigured_SetsUnconfigured()
    {
        var ticket = TicketType.Create(
            Guid.NewGuid(),
            seatMapSectionId: null,
            name: "Draft Unconfigured",
            price: 50m,
            capacity: 100,
            minPerOrder: 1,
            maxPerOrder: 4,
            description: null,
            imageMediaId: null,
            saleStartAt: EventStart.AddDays(-1),
            saleEndAt: EventStart.AddHours(1),
            salesMode: TicketSalesMode.Unconfigured);

        Assert.Equal(TicketSalesMode.Unconfigured, ticket.SalesMode);
        Assert.Null(ticket.SeatMapSectionId);
    }

    [Fact]
    public void Event_SubmitForReview_WithUnconfiguredTicket_ThrowsInvalidOperationException()
    {
        var ev = Event.Create("Live Show", "Desc", "Music", EventMode.Online, null,
            Guid.NewGuid(), null, null, null, null, null, null, null, null, null, null,
            "Org", null, null, Guid.NewGuid(), EventStart, EventEnd);

        var show = ev.AddShow(EventStart.AddHours(1), EventStart.AddHours(3));
        // Add ticket explicitly Unconfigured
        show.AddTicketType(null, "Draft Ticket", 100m, 50, 1, 5, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1), salesMode: TicketSalesMode.Unconfigured);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ev.SubmitForReview(autoApprove: false));

        Assert.Contains("Every active ticket type must be configured before review", ex.Message);
    }

    [Fact]
    public void Event_SubmitForReview_WithClosedUnconfiguredTicket_Succeeds()
    {
        var ev = Event.Create("Live Show", "Desc", "Music", EventMode.Online, null,
            Guid.NewGuid(), null, null, null, null, null, null, null, null, null, null,
            "Org", null, null, Guid.NewGuid(), EventStart, EventEnd);

        var show = ev.AddShow(EventStart.AddHours(1), EventStart.AddHours(3));

        // Ticket 1: Active GA ticket
        show.AddTicketType(null, "Active GA", 100m, 50, 1, 5, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        // Ticket 2: Unconfigured ticket that gets closed before review
        var closedTicket = show.AddTicketType(null, "Cancelled Draft", 50m, 20, 1, 2, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1), salesMode: TicketSalesMode.Unconfigured);
        closedTicket.Close();

        // Submit for review should ignore the closed ticket and succeed
        ev.SubmitForReview(autoApprove: false);

        Assert.Equal(EventStatus.PendingReview, ev.Status);
    }

    [Fact]
    public void Event_Approve_WithUnconfiguredTicket_ThrowsInvalidOperationException()
    {
        var ev = Event.Create("Live Show", "Desc", "Music", EventMode.Online, null,
            Guid.NewGuid(), null, null, null, null, null, null, null, null, null, null,
            "Org", null, null, Guid.NewGuid(), EventStart, EventEnd);

        var show = ev.AddShow(EventStart.AddHours(1), EventStart.AddHours(3));
        show.AddTicketType(null, "Unconfigured", 100m, 50, 1, 5, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1), salesMode: TicketSalesMode.Unconfigured);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ev.Approve());

        Assert.Contains("Every active ticket type must be configured before approval", ex.Message);
    }

    [Fact]
    public void Event_SubmitForReview_WithDefaultGATicket_Succeeds()
    {
        var ev = Event.Create("Live Show", "Desc", "Music", EventMode.Online, null,
            Guid.NewGuid(), null, null, null, null, null, null, null, null, null, null,
            "Org", null, null, Guid.NewGuid(), EventStart, EventEnd);

        var show = ev.AddShow(EventStart.AddHours(1), EventStart.AddHours(3));

        // Ticket created via existing default GA API path (no section, no salesMode specified)
        show.AddTicketType(null, "Standard GA", 100m, 50, 1, 5, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1));

        ev.SubmitForReview(autoApprove: false);

        Assert.Equal(EventStatus.PendingReview, ev.Status);
    }

    [Fact]
    public void Event_RemoveShow_ScheduledShow_RemovesFromEvent()
    {
        var ev = Event.Create("Live Show", "Desc", "Music", EventMode.Online, null,
            Guid.NewGuid(), null, null, null, null, null, null, null, null, null, null,
            "Org", null, null, Guid.NewGuid(), EventStart, EventEnd);

        var show = ev.AddShow(EventStart.AddHours(1), EventStart.AddHours(3));
        Assert.Single(ev.Shows);

        ev.RemoveShow(show.Id);

        Assert.Empty(ev.Shows);
    }

    [Fact]
    public void TicketType_ToDto_ReturnsSalesModeAndPlannedCapacity()
    {
        var ticket = TicketType.Create(Guid.NewGuid(), null, "Draft GA", 50m, 100, 1, 4, null, null,
            EventStart.AddDays(-1), EventStart.AddHours(1), salesMode: TicketSalesMode.Unconfigured, plannedCapacity: 120);

        var dto = ticket.ToDto("VND");

        Assert.Equal(TicketSalesMode.Unconfigured, dto.SalesMode);
        Assert.Equal(120, dto.PlannedCapacity);
    }

    [Fact]
    public void Show_ToDto_ReturnsConfigRevision()
    {
        var show = Show.Create(Guid.NewGuid(), EventStart.AddHours(1), EventStart.AddHours(4), EventStart, EventEnd);
        show.IncrementConfigRevision();

        var dto = show.ToDto("VND");

        Assert.Equal(2, dto.ConfigRevision);
    }
}
