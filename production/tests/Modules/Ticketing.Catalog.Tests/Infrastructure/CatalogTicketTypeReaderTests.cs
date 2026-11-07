using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Services;
using Xunit;

namespace Ticketing.Catalog.Tests.Infrastructure;

/// <summary>
/// CatalogTicketTypeReader chỉ tính IsActive từ trạng thái vé + sale window — đây là
/// hợp đồng thật mà Booking dùng để validate min/max order. Cổng chặn "được bán" là
/// IShowAccessibilityChecker (xem ShowAccessibilityCheckerTests), nên test này khoá
/// đúng ranh giới: vé OnSale trong cửa sổ bán vẫn IsActive=true kể cả khi show/event
/// đã kết thúc — reader không phải nơi chặn trạng thái terminal.
/// </summary>
public sealed class CatalogTicketTypeReaderTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTime Base = new(2030, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task GetById_UsesEventVenueSnapshotAfterSharedVenueChanges()
    {
        var venue = Venue.Create("Original Hall", null, null, null, "Original address", Organizer, Organization);
        var (db, _, ticketId) = await NewShowAsync(venue);
        venue.Update("Renamed Hall", "New province", null, null, "New address");
        await db.SaveChangesAsync();
        var dto = await new CatalogTicketTypeReader(db).GetByIdAsync(ticketId);
        Assert.NotNull(dto);
        Assert.Equal("Original Hall", dto!.VenueName);
        Assert.Equal("Original address", dto.VenueAddressDetail);
        Assert.Null(dto.VenueProvince);
    }

    [Fact]
    public async Task GetById_ReportsSaleWindowState_RegardlessOfShowLifecycle()
    {
        var (db, show, ticketId) = await NewShowAsync();
        var reader = new CatalogTicketTypeReader(db);

        var open = await reader.GetByIdAsync(ticketId);
        Assert.NotNull(open);
        Assert.True(open!.IsActive);

        // Show đóng không làm reader tự tắt: cổng terminal là ShowAccessibilityChecker.
        show.Cancel();
        await db.SaveChangesAsync();
        var afterCancel = await reader.GetByIdAsync(ticketId);
        Assert.NotNull(afterCancel);
        Assert.True(afterCancel!.IsActive);
    }

    [Fact]
    public async Task GetById_ClosedTicketOutsideSaleWindow_IsNotActive()
    {
        var (db, show, ticketId) = await NewShowAsync();
        show.TicketTypes.Single().Close();
        await db.SaveChangesAsync();
        var reader = new CatalogTicketTypeReader(db);

        var dto = await reader.GetByIdAsync(ticketId);

        Assert.NotNull(dto);
        Assert.False(dto!.IsActive);
    }

    [Fact]
    public async Task GetBatch_MissingIds_AreOmitted()
    {
        var (db, _, ticketId) = await NewShowAsync();
        var reader = new CatalogTicketTypeReader(db);

        var batch = await reader.GetBatchByIdsAsync([ticketId, Guid.NewGuid()]);

        Assert.Single(batch);
        Assert.True(batch[ticketId].IsActive);
    }

    private static async Task<(CatalogDbContext Db, Show Show, Guid TicketTypeId)> NewShowAsync(Venue? venue = null)
    {
        var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-tt-reader-{Guid.NewGuid():N}").Options);
        var eventAggregate = Event.Create(
            title: "Event", description: null, category: null, mode: venue is null ? EventMode.Online : EventMode.Offline,
            venueId: venue?.Id, bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null,
            deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
            seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
            bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
            organizerId: Organizer, startAt: Base, endAt: Base.AddDays(2), organizationId: Organization);
        var show = eventAggregate.AddShow(Base.AddHours(1), Base.AddHours(2));
        if (venue is not null)
        {
            db.Venues.Add(venue);
            eventAggregate.CaptureVenueDetails(venue);
            show.AssignMapVersion(Guid.NewGuid());
        }
        // Reader so với đồng hồ thật, nên cửa sổ bán phải quanh DateTime.UtcNow.
        var now = DateTime.UtcNow;
        var ticket = show.AddTicketType(
            null, "GA", 100m, 10, 1, 4, null, null, now.AddDays(-1), now.AddDays(1));
        eventAggregate.SubmitForReview(autoApprove: true, now: Base);
        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();
        return (db, show, ticket.Id);
    }
}
