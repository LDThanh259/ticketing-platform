using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.Catalog.Tests.Application;

/// <summary>
/// Integration tests cho Catalog module — luồng nghiệp vụ đầy đủ theo plan mục 9:
/// Create Event (thiếu banner → fail) → Create Show → Create TicketType (GA/Reserved)
/// → Submit → auto-approve → Published + outbox integration event.
/// Repository thật chạy trên EF InMemory; Media/MapDefinition/Outbox dùng fakes.
/// </summary>
public class CatalogFlowIntegrationTests
{
    private static readonly DateTime EvStart = DateTime.UtcNow.Date.AddDays(-7);
    private static readonly DateTime EvEnd = EvStart.AddDays(90);
    private static readonly Guid OrganizerA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OrganizerB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid OrganizationA = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid SectionA1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid VenueA = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly ITestOutputHelper _output;

    public CatalogFlowIntegrationTests(ITestOutputHelper output) => _output = output;

    // ======================= Harness =======================

    /// <summary>
    /// Tạo harness với repository thật trên CatalogDbContext (EF InMemory).
    /// Nếu InMemory không hỗ trợ AsSplitQuery (relational-only hint) thì pivot
    /// sang fake repository — xem nhận xét dưới.
    /// </summary>
    private static CatalogTestHarness NewHarness()
    {
        var databaseName = $"catalog-tests-{Guid.NewGuid():N}";
        var db = new CatalogDbContext(
            new DbContextOptionsBuilder<CatalogDbContext>()
                .UseInMemoryDatabase(databaseName)
                .Options);
        db.EventCategories.AddRange(CategoryCatalog.All.Select((category, index) =>
            EventCategory.Create(category.Slug, category.Name, index)));
        db.Venues.Add(Venue.Create("Test Hall", null, null, null, null, OrganizerA, OrganizationA, VenueA));
        db.SaveChanges();
        return new CatalogTestHarness(databaseName, new CatalogRepository(db));
    }

    private static CreateEventCommandHandler CreateEvent(CatalogTestHarness h)
        => new(h.Repository, h.Media, NullLogger<CreateEventCommandHandler>.Instance);

    private static UpdateEventCommandHandler UpdateEvent(CatalogTestHarness h)
        => new(h.Repository, h.Media, h.TransactionProbe, NullLogger<UpdateEventCommandHandler>.Instance);

    private static SubmitEventCommandHandler SubmitEvent(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, h.Options, h.MapVersions, h.CurrencySupport, NullLogger<SubmitEventCommandHandler>.Instance);

    private static ReviewEventCommandHandler ReviewEvent(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, h.Audit, h.MapVersions, h.CurrencySupport);

    private static CancelEventCommandHandler CancelEvent(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, NullLogger<CancelEventCommandHandler>.Instance);

    private static CreateShowCommandHandler CreateShow(CatalogTestHarness h)
        => new(h.Repository, NullLogger<CreateShowCommandHandler>.Instance);

    private static CancelShowCommandHandler CancelShow(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, NullLogger<CancelShowCommandHandler>.Instance);

    private static CreateTicketTypeCommandHandler CreateTicketType(CatalogTestHarness h)
        => new(h.Repository, h.MapVersions, h.Media, NullLogger<CreateTicketTypeCommandHandler>.Instance);

    private static UpdateVenueCommandHandler UpdateVenue(CatalogTestHarness h)
        => new(h.Repository, NullLogger<UpdateVenueCommandHandler>.Instance);

    private static UpdateTicketTypeCommandHandler UpdateTicketType(CatalogTestHarness h)
        => new(h.Repository, h.MapVersions, NullLogger<UpdateTicketTypeCommandHandler>.Instance);

    private static AssignMapVersionCommandHandler AssignMapVersion(CatalogTestHarness h)
        => new(h.Repository, h.MapVersions);

    private static CloseTicketTypeCommandHandler CloseTicketType(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, NullLogger<CloseTicketTypeCommandHandler>.Instance);

    private static PublicEventQueries PublicQueries(CatalogTestHarness h) => new(h.Repository);
    private static OrganizerEventQueries OrganizerQueries(CatalogTestHarness h) => new(h.Repository, new SystemTime());

    private static CreateEventCommand NewCreateCommand(Guid organizer, Guid banner, Guid? clientId = null) =>
        new(Title: "Rock Fest", Description: "desc", CategorySlugs: ["live-music"], Mode: EventMode.Online, VenueId: null, BannerMediaId: banner, BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null, BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
            OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
            OrganizerId: organizer, StartAt: EvStart, EndAt: EvEnd,
            OrganizationId: OrganizationA, ClientId: clientId);

    private static CreateEventCommand NewOfflineCommand(Guid organizer, Guid banner, Guid venueId, Guid? clientId = null)
        => NewCreateCommand(organizer, banner, clientId) with { Mode = EventMode.Offline, VenueId = venueId };

    private static MapSectionDto SeatedSnapshotSection(Guid sectionId, int capacity) => new(
        sectionId, "Section A", 1, [0, 0, 10, 0, 10, 10, 0, 10], null, null, capacity,
        [new MapRowDto(
            Guid.NewGuid(), "A", 0, capacity,
            Enumerable.Range(1, capacity)
                .Select(number => new MapSeatDto(Guid.NewGuid(), number.ToString(), null, null, true))
                .ToList(), true)]);

    // ======================= Múi giờ =======================

    [Fact]
    public async Task CreateEvent_InheritsVenueTimeZone_UnlessOverridden_AndRejectsInvalid()
    {
        var h = NewHarness();
        await UpdateVenue(h).HandleAsync(new UpdateVenueCommand(VenueA, OrganizerA, "Test Hall", null, null, null, null,
            OrganizationA, TimeZone: "Asia/Bangkok"));

        var inherited = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var overridden = await CreateEvent(h).HandleAsync(
            NewOfflineCommand(OrganizerA, h.Banner(), VenueA) with { TimeZone = "Asia/Tokyo" });
        var online = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));

        Assert.Equal("Asia/Bangkok", inherited.TimeZone);
        Assert.Equal("Asia/Tokyo", overridden.TimeZone);
        Assert.Equal("Asia/Ho_Chi_Minh", online.TimeZone);
        await Assert.ThrowsAsync<ValidationException>(() => CreateEvent(h).HandleAsync(
            NewCreateCommand(OrganizerA, h.Banner()) with { TimeZone = "Nowhere/Here" }));
        await Assert.ThrowsAsync<ValidationException>(() => UpdateVenue(h).HandleAsync(
            new UpdateVenueCommand(VenueA, OrganizerA, "Test Hall", null, null, null, null, OrganizationA, TimeZone: "GMT+7")));
    }

    // ======================= 1. Tạo Event — banner bắt buộc =======================

    [Fact]
    public async Task CreateEvent_MissingBanner_Rejects_AndNoOutbox()
    {
        var h = NewHarness();
        var cmd = NewCreateCommand(OrganizerA, banner: Guid.Empty);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => CreateEvent(h).HandleAsync(cmd));

        Assert.Equal(BusinessErrorCodes.MediaBannerNotFound, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written); // Draft — không phát outbox
    }

    [Fact]
    public async Task CreateEvent_BannerNotExistsInMedia_Rejects()
    {
        var h = NewHarness();
        // banner chưa được upload ở Media module → ExistsAsync = false
        var cmd = NewCreateCommand(OrganizerA, banner: Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<ValidationException>(() => CreateEvent(h).HandleAsync(cmd));

        Assert.Equal(BusinessErrorCodes.MediaBannerNotFound, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateEvent_ValidBanner_CreatesDraft_AndAttachesOwner()
    {
        var h = NewHarness();
        var banner = h.Banner();

        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, banner));

        Assert.Equal(EventStatus.Draft, ev.Status);
        Assert.Equal(banner, ev.BannerMediaId);
        Assert.Equal(OrganizerA, ev.OrganizerId);
        // AttachOwnerAsync được gọi sau khi tạo — liên kết ngược tới Media
        Assert.Contains(h.Media.AttachCalls, c => c.MediaId == banner && c.OwnerModule == "Catalog" && c.OwnerEntityId == ev.Id);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateEvent_ClientId_RetryReturnsSameEvent()
    {
        var h = NewHarness();
        var clientId = Guid.NewGuid();
        var command = NewCreateCommand(OrganizerA, h.Banner(), clientId);

        var first = await CreateEvent(h).HandleAsync(command);
        var retry = await CreateEvent(h).HandleAsync(command);

        Assert.Equal(first.Id, retry.Id);
        Assert.Equal(clientId, retry.Id);
        Assert.Single(h.Media.AttachCalls);
    }

    [Fact]
    public async Task CreateEvent_OfflineWithoutVenue_Rejects()
    {
        var h = NewHarness();
        var banner = h.Banner();
        var cmd = new CreateEventCommand(
            Title: "Offline", Description: null, CategorySlugs: [], Mode: EventMode.Offline, VenueId: null, BannerMediaId: banner, BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null, BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
            OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
            OrganizerId: OrganizerA, StartAt: EvStart, EndAt: EvEnd, OrganizationId: OrganizationA);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => CreateEvent(h).HandleAsync(cmd));

        Assert.Equal(BusinessErrorCodes.VenueNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task CreateEvent_OfflineWithUnknownVenue_Rejects()
    {
        var h = NewHarness();
        var banner = h.Banner();
        var cmd = new CreateEventCommand(
            Title: "Offline", Description: null, CategorySlugs: [], Mode: EventMode.Offline, VenueId: Guid.NewGuid(), BannerMediaId: banner, BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null, BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
            OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
            OrganizerId: OrganizerA, StartAt: EvStart, EndAt: EvEnd, OrganizationId: OrganizationA);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => CreateEvent(h).HandleAsync(cmd));

        Assert.Equal(BusinessErrorCodes.VenueNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task UpdateEvent_ChangingModeClearsMapVersion()
    {
        var h = NewHarness();
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 100)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(
            show.Id, OrganizerA, mapVersionId, OrganizationA));

        var updated = await UpdateEvent(h).HandleAsync(new UpdateEventCommand(
            EventId: ev.Id,
            Title: "Rock Fest",
            Description: "desc",
            CategorySlugs: ["live-music"],
            Mode: EventMode.Online,
            VenueId: null,
            BannerMediaId: h.Banner(),
            BannerMobileMediaId: null,
            DeliveryMode: null,
            RefundPolicy: null,
            SupportContactName: null,
            SupportContactPhone: null,
            SeoKeywords: null,
            BankName: null,
            BankAccountNumber: null,
            BankAccountHolder: null,
            BankBranch: null,
            OrganizerName: null,
            OrganizerInfo: null,
            OrganizerLogoMediaId: null,
            StartAt: EvStart,
            EndAt: EvEnd,
            OrganizationId: OrganizationA), OrganizerA);

        Assert.Null(updated.Shows.Single().MapVersionId);
    }

    [Fact]
    public async Task UpdateDuplicatedEvent_VenueDetailsDoNotChangeSourceOrSharedVenue()
    {
        var h = NewHarness();
        var source = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var duplicateId = await new EventObjectDuplicator(h.Repository).DuplicateAsync(source.Id, OrganizerA, OrganizationA);
        var edited = await UpdateEvent(h).HandleAsync(new UpdateEventCommand(
            duplicateId, "Copied concert", null, [], EventMode.Offline, VenueA,
            h.Banner(), null, null, null, null, null, null, null, null, null, null, null, null, null,
            EvStart, EvEnd, OrganizationId: OrganizationA,
            VenueSnapshot: new Ticketing.Catalog.Application.Dtos.VenueDto
            {
                Id = VenueA, Name = "Hall for the copy", AddressDetail = "Address for the copy"
            }), OrganizerA);

        Assert.Equal("Hall for the copy", edited.VenueName);
        Assert.Equal("Address for the copy", edited.ToDto().VenueSnapshot!.AddressDetail);
        Assert.Equal("Test Hall", (await h.Repository.GetEventByIdAsync(source.Id))!.VenueName);
        Assert.Equal("Test Hall", (await h.Repository.GetVenueByIdAsync(VenueA))!.Name);
    }

    [Fact]
    public async Task CreateEvent_SelectedVenueWithEditedDetails_OnlyCreatesEventSnapshot()
    {
        var h = NewHarness();
        var command = NewOfflineCommand(OrganizerA, h.Banner(), VenueA) with
        {
            VenueSnapshot = new Ticketing.Catalog.Application.Dtos.VenueDto
            {
                Id = VenueA, Name = "Event-specific hall", AddressDetail = "Event-specific address"
            }
        };
        var created = await CreateEvent(h).HandleAsync(command);
        Assert.Equal(VenueA, created.VenueId);
        Assert.Equal("Event-specific hall", created.VenueName);
        Assert.Equal("Event-specific address", created.VenueAddressDetail);
        Assert.Equal("Test Hall", (await h.Repository.GetVenueByIdAsync(VenueA))!.Name);
    }

    // ======================= 2. Show =======================

    [Fact]
    public async Task CreateShow_OutOfEventRange_Rejects()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(-1), EvStart.AddDays(1), OrganizationId: OrganizationA)));

        Assert.Equal(BusinessErrorCodes.ShowTimeOutOfEventRange, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateShow_Valid_AddsToEvent()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));

        var show = await CreateShow(h).HandleAsync(
            new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        Assert.Equal(ShowStatus.Scheduled, show.Status);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateShow_ClientId_RetryReturnsSameShow()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var clientId = Guid.NewGuid();
        var command = new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2),
            OrganizationId: OrganizationA, ClientId: clientId);

        var first = await CreateShow(h).HandleAsync(command);
        var retry = await CreateShow(h).HandleAsync(command);

        Assert.Equal(first.Id, retry.Id);
        var aggregate = await h.Repository.GetEventByIdAsync(ev.Id, default);
        Assert.NotNull(aggregate);
        Assert.Single(aggregate!.Shows);
    }


    private static CreateTicketTypeCommand NewGaCommand(Guid showId, Guid organizer, int capacity = 50) =>
        new(ShowId: showId, OrganizerId: organizer, SeatMapSectionId: null, Name: "GA", Price: 100m, Capacity: capacity, Description: null, ImageMediaId: null,
            MinPerOrder: 1, MaxPerOrder: 10,
            SaleStartAt: DateTime.UtcNow.AddDays(-1), SaleEndAt: DateTime.UtcNow.AddDays(30),
            OrganizationId: OrganizationA);

    private static CreateTicketTypeCommand NewReservedCommand(Guid showId, Guid organizer, Guid section, int capacity) =>
        new(ShowId: showId, OrganizerId: organizer, SeatMapSectionId: section, Name: "VIP", Price: 300m, Capacity: capacity, Description: null, ImageMediaId: null,
            MinPerOrder: 1, MaxPerOrder: 5,
            SaleStartAt: DateTime.UtcNow.AddDays(-1), SaleEndAt: DateTime.UtcNow.AddDays(30),
            OrganizationId: OrganizationA);

    [Fact]
    public async Task CreateTicketType_GA_OnSale()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var tt = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA));

        Assert.Null(tt.SeatMapSectionId);
        Assert.Equal(TicketTypeStatus.OnSale, tt.Status);
        Assert.Empty(h.Outbox.Written); // TicketTypeCreated khi Draft — không outbox
    }

    [Fact]
    public async Task CreateTicketType_VndFractionalPrice_IsRejected()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()) with { Currency = "VND" });
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var error = await Assert.ThrowsAsync<ValidationException>(() => CreateTicketType(h).HandleAsync(
            NewGaCommand(show.Id, OrganizerA) with { Price = 350.5m }));

        Assert.Equal(BusinessErrorCodes.ValidationError, error.ErrorCode);
        var aggregate = await h.Repository.GetEventByIdAsync(ev.Id);
        Assert.Empty(aggregate!.Shows.Single().TicketTypes);
    }

    [Fact]
    public async Task CreateTicketType_ClientId_RetryReturnsSameTicket()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var clientId = Guid.NewGuid();
        var command = NewGaCommand(show.Id, OrganizerA) with { ClientId = clientId };

        var first = await CreateTicketType(h).HandleAsync(command);
        var retry = await CreateTicketType(h).HandleAsync(command);

        Assert.Equal(first.Id, retry.Id);
        var aggregate = await h.Repository.GetEventByIdAsync(ev.Id, default);
        Assert.NotNull(aggregate);
        Assert.Single(aggregate!.Shows.Single(s => s.Id == show.Id).TicketTypes);
    }

    [Fact]
    public async Task CreateTicketType_EmptyClientId_DoesNotCreateAnEmptyId()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var command = NewGaCommand(show.Id, OrganizerA) with { ClientId = Guid.Empty };

        var first = await CreateTicketType(h).HandleAsync(command);
        var second = await CreateTicketType(h).HandleAsync(command);

        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.NotEqual(Guid.Empty, second.Id);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task CreateTicketType_ClientId_CannotBeReusedAcrossShows()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var firstShow = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var secondShow = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(3), EvStart.AddDays(4), OrganizationId: OrganizationA));
        var clientId = Guid.NewGuid();
        await CreateTicketType(h).HandleAsync(NewGaCommand(firstShow.Id, OrganizerA) with { ClientId = clientId });

        var ex = await Assert.ThrowsAsync<ConflictException>(() => CreateTicketType(h).HandleAsync(
            NewGaCommand(secondShow.Id, OrganizerA) with { ClientId = clientId }));

        Assert.Equal(BusinessErrorCodes.EventNotEditable, ex.ErrorCode);
    }

    [Fact]
    public async Task CreateTicketType_ClientId_RejectsDifferentRequest()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var clientId = Guid.NewGuid();
        var command = NewGaCommand(show.Id, OrganizerA) with { ClientId = clientId };
        var first = await CreateTicketType(h).HandleAsync(command);

        var mismatches = new[]
        {
            command with { SeatMapSectionId = SectionA1 },
            command with { Name = "GA changed" },
            command with { Price = 101m },
            command with { Capacity = 51 },
            command with { MinPerOrder = 2 },
            command with { MaxPerOrder = 11 },
            command with { Description = "changed" },
            command with { ImageMediaId = Guid.NewGuid() },
            command with { SaleStartAt = command.SaleStartAt.AddDays(1) },
            command with { SaleEndAt = command.SaleEndAt.AddDays(1) },
        };

        foreach (var mismatch in mismatches)
        {
            var ex = await Assert.ThrowsAsync<ConflictException>(() => CreateTicketType(h).HandleAsync(mismatch));
            Assert.Equal(BusinessErrorCodes.EventNotEditable, ex.ErrorCode);
        }

        var aggregate = await h.Repository.GetEventByIdAsync(ev.Id, default);
        var saved = aggregate!.Shows.Single(s => s.Id == show.Id).TicketTypes.Single(t => t.Id == first.Id);
        Assert.Equal(first.Name, saved.Name);
        Assert.Equal(first.Price, saved.Price);
        Assert.Equal(first.Capacity, saved.Capacity);
        Assert.Equal(first.MinPerOrder, saved.MinPerOrder);
        Assert.Equal(first.MaxPerOrder, saved.MaxPerOrder);
        Assert.Equal(first.Description, saved.Description);
        Assert.Equal(first.ImageMediaId, saved.ImageMediaId);
        Assert.Equal(first.SaleStartAt, saved.SaleStartAt);
        Assert.Equal(first.SaleEndAt, saved.SaleEndAt);
        Assert.Null(saved.SeatMapSectionId);
    }

    [Fact]
    public async Task CreateTicketType_Reserved_RequiresAssignedMapVersion()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 10)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionNotFound, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateTicketType_Reserved_CapacityExceedsSection_Rejects()
    {
        var h = NewHarness();
        var venueId = VenueA;
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            venueId, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 100)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), venueId));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA));

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 101)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionCapacityExceeded, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateTicketType_Reserved_ValidCapacity_Succeeds()
    {
        var h = NewHarness();
        var venueId = VenueA;
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            venueId, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 100)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), venueId));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA));

        var tt = await CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 100));

        Assert.Equal(SectionA1, tt.SeatMapSectionId);
        Assert.Equal(100, tt.Capacity);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task AssignMapVersion_CandidateCapacityBelowLinkedTicket_Rejects()
    {
        var h = NewHarness();
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 50)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        show.AddTicketType(SectionA1, "VIP", 300m, 80, 1, 5, null, null,
            EvStart.AddDays(-1), EvStart.AddDays(1));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => AssignMapVersion(h).HandleAsync(
            new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionCapacityExceeded, ex.ErrorCode);
    }

    [Fact]
    public async Task AssignMapVersion_RejectsLegacyDuplicateSectionLinks()
    {
        var h = NewHarness();
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 100)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        show.AddTicketType(SectionA1, "VIP A", 300m, 100, 1, 4, null, null,
            EvStart.AddDays(-1), EvStart.AddDays(1));
        show.AddTicketType(SectionA1, "VIP B", 300m, 100, 1, 4, null, null,
            EvStart.AddDays(-1), EvStart.AddDays(1));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => AssignMapVersion(h).HandleAsync(
            new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionCapacityExceeded, ex.ErrorCode);
        Assert.Null(show.MapVersionId);
    }

    [Fact]
    public async Task AssignMapVersion_RejectsCancelledShowAsConflict()
    {
        var h = NewHarness();
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 100)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        show.Cancel(EvStart.AddHours(1));

        var ex = await Assert.ThrowsAsync<ConflictException>(() => AssignMapVersion(h).HandleAsync(
            new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA)));

        Assert.Equal(BusinessErrorCodes.ShowNotEditable, ex.ErrorCode);
        Assert.Null(show.MapVersionId);
    }

    [Fact]
    public async Task CreateTicketType_AssignedSnapshotWinsOverLiveCapacity()
    {
        var h = NewHarness();
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 50)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => CreateTicketType(h).HandleAsync(
            NewReservedCommand(show.Id, OrganizerA, SectionA1, 80)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionCapacityExceeded, ex.ErrorCode);
    }

    [Fact]
    public async Task UpdateTicketType_SectionRelinkRequiresAssignedMapVersion()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var ticket = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 10));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => UpdateTicketType(h).HandleAsync(
            new UpdateTicketTypeCommand(ticket.Id, OrganizerA, SectionA1, true, null, OrganizationA, ticket.Revision)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task UpdateTicketType_GAEditDoesNotRequireAssignedMapVersion()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var ticket = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 10));

        var updated = await UpdateTicketType(h).HandleAsync(new UpdateTicketTypeCommand(
            ticket.Id, OrganizerA, null, false, 20, OrganizationA, ticket.Revision));
        updated = await UpdateTicketType(h).HandleAsync(new UpdateTicketTypeCommand(
            ticket.Id, OrganizerA, null, true, 25, OrganizationA, updated.Revision));

        Assert.Null(updated.SeatMapSectionId);
        Assert.Equal(25, updated.Capacity);
        var current = await h.Repository.GetEventByShowIdAsync(show.Id);
        var saved = current!.Shows.Single().TicketTypes.Single(t => t.Id == ticket.Id);
        Assert.Null(saved.SeatMapSectionId);
        Assert.Equal(25, saved.Capacity);
    }

    [Fact]
    public async Task SectionBackedCapacity_UsesExactSeatedAndUpperBoundGaRules()
    {
        var seated = NewHarness();
        var seatedVersion = Guid.NewGuid();
        seated.MapVersions.Seed(seatedVersion, new VenueMapDto(
            VenueA, null, 0, null, 1, [SeatedSnapshotSection(SectionA1, 5)]));
        var seatedEvent = await CreateEvent(seated).HandleAsync(NewOfflineCommand(OrganizerA, seated.Banner(), VenueA));
        var seatedShow = await CreateShow(seated).HandleAsync(new CreateShowCommand(
            seatedEvent.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await AssignMapVersion(seated).HandleAsync(new AssignMapVersionCommand(seatedShow.Id, OrganizerA, seatedVersion, OrganizationA));
        await Assert.ThrowsAsync<ValidationException>(() => CreateTicketType(seated).HandleAsync(
            NewReservedCommand(seatedShow.Id, OrganizerA, SectionA1, 4)));
        await CreateTicketType(seated).HandleAsync(NewReservedCommand(seatedShow.Id, OrganizerA, SectionA1, 5));

        var ga = NewHarness();
        var gaSection = Guid.NewGuid();
        var gaVersion = Guid.NewGuid();
        ga.MapVersions.Seed(gaVersion, new VenueMapDto(
            VenueA, null, 0, null, 1,
            [new MapSectionDto(gaSection, "GA", 0, [0, 0, 10, 0, 10, 10], "#3b82f6", 10, 0, [])]));
        var gaEvent = await CreateEvent(ga).HandleAsync(NewOfflineCommand(OrganizerA, ga.Banner(), VenueA));
        var gaShow = await CreateShow(ga).HandleAsync(new CreateShowCommand(
            gaEvent.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await AssignMapVersion(ga).HandleAsync(new AssignMapVersionCommand(gaShow.Id, OrganizerA, gaVersion, OrganizationA));
        await Assert.ThrowsAsync<ValidationException>(() => CreateTicketType(ga).HandleAsync(new CreateTicketTypeCommand(
            gaShow.Id, OrganizerA, gaSection, "GA too large", 100m, 11, 1, 10, null, null,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), OrganizationA)));
        var gaTicket = await CreateTicketType(ga).HandleAsync(new CreateTicketTypeCommand(
            gaShow.Id, OrganizerA, gaSection, "GA", 100m, 7, 1, 10, null, null,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), OrganizationA));
        Assert.Equal(7, gaTicket.Capacity);
    }

    [Fact]
    public async Task UpdateTicketType_RejectsStaleExpectedRevision()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var ticket = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 10));

        var updated = await UpdateTicketType(h).HandleAsync(new UpdateTicketTypeCommand(
            ticket.Id, OrganizerA, null, false, 12, OrganizationA, ticket.Revision));
        var ex = await Assert.ThrowsAsync<ConflictException>(() => UpdateTicketType(h).HandleAsync(new UpdateTicketTypeCommand(
            ticket.Id, OrganizerA, null, false, 13, OrganizationA, ticket.Revision)));

        Assert.Equal(BusinessErrorCodes.MapVersionConflict, ex.ErrorCode);
        Assert.Equal(12, updated.Capacity);
        Assert.Equal(2, updated.Revision);

        var missing = await Assert.ThrowsAsync<ConflictException>(() => UpdateTicketType(h).HandleAsync(new UpdateTicketTypeCommand(
            ticket.Id, OrganizerA, null, false, 14, OrganizationA)));
        Assert.Equal(BusinessErrorCodes.MapVersionConflict, missing.ErrorCode);
    }

    [Fact]
    public async Task UpdateTicketType_RejectsNonPositiveCapacity()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var ticket = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 10));

        foreach (var capacity in new[] { -1, 0 })
        {
            var ex = await Assert.ThrowsAsync<ValidationException>(() => UpdateTicketType(h).HandleAsync(
                new UpdateTicketTypeCommand(ticket.Id, OrganizerA, null, false, capacity, OrganizationA, ticket.Revision)));
            Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
            Assert.Equal(400, ex.StatusCode);
        }

        var current = await h.Repository.GetEventByShowIdAsync(show.Id);
        Assert.Equal(10, current!.Shows.Single().TicketTypes.Single(t => t.Id == ticket.Id).Capacity);
    }

    [Fact]
    public async Task CreateTicketType_OnlineEvent_RejectsSectionBelongingToVenue()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, 10)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionNotFound, ex.ErrorCode);
    }

    // ======================= 4. Phân quyền cross-organizer (403) =======================

    [Fact]
    public async Task OrganizerB_CannotTouchDraftEventOfOrganizerA()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var tt = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA));

        // B update Event của A → NotFound (không lộ tồn tại)
        var exUpdate = await Assert.ThrowsAsync<NotFoundException>(() =>
            UpdateEvent(h).HandleAsync(
                new UpdateEventCommand(ev.Id, "Hacked", null, [], EventMode.Online, null, h.Banner(), null, null, null, null, null, null, null, null, null, null, null, null, null, EvStart, EvEnd, OrganizationId: OrganizationA),
                OrganizerB));
        Assert.Equal(BusinessErrorCodes.EventNotFound, exUpdate.ErrorCode);

        // B submit Event của A → NotFound
        var exSubmit = await Assert.ThrowsAsync<NotFoundException>(() =>
            SubmitEvent(h).HandleAsync(new SubmitEventCommand(ev.Id, OrganizerB, OrganizationA)));
        Assert.Equal(BusinessErrorCodes.EventNotFound, exSubmit.ErrorCode);

        // B tạo TicketType trên show của A → Forbidden (403)
        var exCreateTt = await Assert.ThrowsAsync<ForbiddenException>(() =>
            CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerB)));
        Assert.Equal(BusinessErrorCodes.EventNotOwned, exCreateTt.ErrorCode);
        Assert.Equal(403, exCreateTt.StatusCode);

        // B close TicketType của A → Forbidden (403)
        var exCloseTt = await Assert.ThrowsAsync<ForbiddenException>(() =>
            CloseTicketType(h).HandleAsync(new CloseTicketTypeCommand(tt.Id, OrganizerB, OrganizationA)));
        Assert.Equal(BusinessErrorCodes.EventNotOwned, exCloseTt.ErrorCode);
        Assert.Equal(403, exCloseTt.StatusCode);

        // B hủy Show của A → Forbidden (403)
        var exCancelShow = await Assert.ThrowsAsync<ForbiddenException>(() =>
            CancelShow(h).HandleAsync(new CancelShowCommand(show.Id, OrganizerB, "nope", OrganizationA)));
        Assert.Equal(403, exCancelShow.StatusCode);

        // B xem draft Event của A → NotFound (bảo mật theo thiết kế public-hidden)
        var exView = await Assert.ThrowsAsync<NotFoundException>(() =>
            OrganizerQueries(h).GetMyEventAsync(ev.Id, OrganizerB, OrganizationA));
        Assert.Equal(BusinessErrorCodes.EventNotFound, exView.ErrorCode);

        // A vẫn sở hữu event — không bị B tác động
        var ownView = await OrganizerQueries(h).GetMyEventAsync(ev.Id, OrganizerA, OrganizationA);
        Assert.Equal(ev.Id, ownView.Id);
    }

    // ======================= 5. Submit → Published + Outbox =======================

    private async Task<(CatalogTestHarness H, Guid EventId, Guid ShowId, Guid GaId, Guid ReservedId)> BuildPublishableEventAsync(string? currency = null)
    {
        var h = NewHarness();
        var venueId = VenueA;
        var mapVersionId = Guid.NewGuid();
        h.MapVersions.Seed(mapVersionId, new VenueMapDto(
            venueId, null, 0, null, 1,
            [SeatedSnapshotSection(SectionA1, 100)]));
        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), venueId) with { Currency = currency });
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var ga = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 50));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(show.Id, OrganizerA, mapVersionId, OrganizationA));
        var reserved = await CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 100));
        return (h, ev.Id, show.Id, ga.Id, reserved.Id);
    }

    [Fact]
    public async Task Submit_PublishesEvent_AndWritesEventPublishedOutbox()
    {
        var (h, eventId, _, gaId, reservedId) = await BuildPublishableEventAsync();
        Assert.Empty(h.Outbox.Written); // trước submit — không có outbox

        var ev = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        Assert.Equal(EventStatus.Published, ev.Status);
        Assert.Equal("USD", ev.Currency);
        Assert.NotNull(ev.ApprovedAt);

        // Chỉ đúng 1 outbox message: EventPublishedIntegrationEvent gộp toàn bộ TicketType
        var msg = Assert.Single(h.Outbox.Written);
        Assert.Equal("event", msg.AggregateType);
        Assert.Equal(eventId.ToString(), msg.AggregateId);
        Assert.Equal("catalog.event.published", msg.EventType);
        var payload = Assert.IsType<EventPublishedIntegrationEvent>(msg.Payload);
        Assert.Equal(eventId, payload.EventId);
        Assert.Equal(OrganizerA, payload.OrganizerId);
        Assert.Equal(2, payload.TicketTypes.Count);
        Assert.Contains(payload.TicketTypes, t => t.TicketTypeId == gaId && t.SeatMapSectionId is null);
        Assert.Contains(payload.TicketTypes, t => t.TicketTypeId == reservedId && t.SeatMapSectionId == SectionA1);
        var show = await h.Repository.GetEventByIdAsync(eventId, default);
        Assert.NotNull(show!.Shows.Single().MapVersionId);
        Assert.Null(payload.TicketTypes.Single(t => t.TicketTypeId == gaId).MapVersionId);
        Assert.Null(payload.TicketTypes.Single(t => t.TicketTypeId == reservedId).MapVersionId);
    }

    [Fact]
    public async Task Submit_RejectsEventCurrencyUnsupportedByEnabledProviders()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync("VND");
        h.Options.AutoApproveEvents = true;
        h.CurrencySupport = new StubEventPaymentCurrencySupport("USD");

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA)));

        Assert.Equal(BusinessErrorCodes.EventCurrencyNotSupported, error.ErrorCode);
        Assert.Contains("not supported by any enabled payment provider", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EventStatus.Draft, (await h.Repository.GetEventByIdAsync(eventId))!.Status);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task Review_RejectsEventCurrencyUnsupportedByEnabledProviders()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync("VND");
        h.Options.AutoApproveEvents = false;
        h.CurrencySupport = new StubEventPaymentCurrencySupport("USD");
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var error = await Assert.ThrowsAsync<ValidationException>(() => ReviewEvent(h).HandleAsync(
            new ReviewEventCommand(eventId, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: OrganizerB)));

        Assert.Equal(BusinessErrorCodes.EventCurrencyNotSupported, error.ErrorCode);
        Assert.Equal(EventStatus.PendingReview, (await h.Repository.GetEventByIdAsync(eventId))!.Status);
        Assert.DoesNotContain(h.Outbox.Written, message => message.EventType == CatalogEventTypes.EventPublished);
    }

    [Fact]
    public async Task UpdateVenue_AfterEventPublished_PreservesEventSnapshot()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        await UpdateVenue(h).HandleAsync(
            new UpdateVenueCommand(
                VenueA, OrganizerA, "Changed Hall", "Hà Nội", null, null, "Changed address", OrganizationA));

        Assert.Equal("Changed Hall", (await h.Repository.GetVenueByIdAsync(VenueA))!.Name);
        var existingEvent = (await h.Repository.GetEventByIdAsync(eventId))!;
        Assert.Equal("Test Hall", existingEvent.VenueName);
        Assert.Equal("Test Hall", existingEvent.ToPublicDto().VenueSnapshot!.Name);
    }

    [Fact]
    public async Task Submit_ExcludesCancelledAndCompletedShowsFromPublishedPayload()
    {
        var (h, eventId, _, activeGaId, activeReservedId) = await BuildPublishableEventAsync();
        var aggregate = await h.Repository.GetEventByIdAsync(eventId);
        var cancelled = aggregate!.AddShow(EvStart.AddDays(10), EvStart.AddDays(11));
        var cancelledTicket = cancelled.AddTicketType(
            null, "Cancelled GA", 10m, 5, 1, 5, null, null,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        cancelled.Cancel();
        var completed = aggregate.AddShow(EvStart.AddDays(12), EvStart.AddDays(13));
        var completedTicket = completed.AddTicketType(
            null, "Completed GA", 10m, 5, 1, 5, null, null,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        completed.MarkOngoing();
        completed.MarkCompleted();
        await h.Repository.SaveChangesAsync();

        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var payload = Assert.IsType<EventPublishedIntegrationEvent>(Assert.Single(h.Outbox.Written).Payload);
        Assert.Contains(payload.TicketTypes, ticket => ticket.TicketTypeId == activeGaId);
        Assert.Contains(payload.TicketTypes, ticket => ticket.TicketTypeId == activeReservedId);
        Assert.DoesNotContain(payload.TicketTypes, ticket => ticket.TicketTypeId == cancelledTicket.Id);
        Assert.DoesNotContain(payload.TicketTypes, ticket => ticket.TicketTypeId == completedTicket.Id);
    }

    [Fact]
    public async Task Review_ApproveAfterOnlyShowCancelled_Rejects_AndWritesNoOutbox()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        h.Options.AutoApproveEvents = false;
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        // Suất bị hủy sau khi submit, trước lúc duyệt tay.
        var aggregate = await h.Repository.GetEventByIdAsync(eventId);
        aggregate!.Shows.Single().Cancel();
        await h.Repository.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() => ReviewEvent(h).HandleAsync(
            new ReviewEventCommand(eventId, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: OrganizerB)));

        var after = await h.Repository.GetEventByIdAsync(eventId);
        Assert.Equal(EventStatus.PendingReview, after!.Status);
        Assert.DoesNotContain(h.Outbox.Written, w => w.EventType == CatalogEventTypes.EventPublished);
    }

    [Fact]
    public async Task Review_ApproveExcludesCancelledAndCompletedShowsFromPublishedPayload()
    {
        var (h, eventId, _, activeGaId, activeReservedId) = await BuildPublishableEventAsync();
        var aggregate = await h.Repository.GetEventByIdAsync(eventId);
        var cancelled = aggregate!.AddShow(EvStart.AddDays(10), EvStart.AddDays(11));
        var cancelledTicket = cancelled.AddTicketType(
            null, "Cancelled GA", 10m, 5, 1, 5, null, null,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        cancelled.Cancel();
        var completed = aggregate.AddShow(EvStart.AddDays(12), EvStart.AddDays(13));
        var completedTicket = completed.AddTicketType(
            null, "Completed GA", 10m, 5, 1, 5, null, null,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        completed.MarkOngoing();
        completed.MarkCompleted();
        await h.Repository.SaveChangesAsync();

        // Manual approval dựng payload riêng, không dùng lại đường của Submit.
        h.Options.AutoApproveEvents = false;
        var pending = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        var expectedAfterPostgresRoundTrip = new DateTime(
            pending.UpdatedAt.Ticks - pending.UpdatedAt.Ticks % 10 + 9,
            DateTimeKind.Utc);
        await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            eventId, Approve: true, Reason: null, ExpectedUpdatedAt: expectedAfterPostgresRoundTrip, ReviewerId: OrganizerB));

        var payload = Assert.IsType<EventPublishedIntegrationEvent>(
            Assert.Single(h.Outbox.Written, x => x.EventType == CatalogEventTypes.EventPublished).Payload);
        Assert.Contains(payload.TicketTypes, ticket => ticket.TicketTypeId == activeGaId);
        Assert.Contains(payload.TicketTypes, ticket => ticket.TicketTypeId == activeReservedId);
        Assert.DoesNotContain(payload.TicketTypes, ticket => ticket.TicketTypeId == cancelledTicket.Id);
        Assert.DoesNotContain(payload.TicketTypes, ticket => ticket.TicketTypeId == completedTicket.Id);
    }

    [Fact]
    public async Task Review_ApproveExcludesClosedTicketTypesFromPublishedPayload()
    {
        var (h, eventId, _, activeGaId, activeReservedId) = await BuildPublishableEventAsync();
        var aggregate = await h.Repository.GetEventByIdAsync(eventId);
        // Suất vẫn mở, nhưng một loại vé trong đó đã đóng: vé đóng là đã rút khỏi bán.
        var closedTicket = aggregate!.Shows.Single(s => s.TicketTypes.Count > 0)
            .AddTicketType(null, "Closed GA", 10m, 5, 1, 5, null, null,
                DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        closedTicket.Close();
        await h.Repository.SaveChangesAsync();

        h.Options.AutoApproveEvents = false;
        var pending = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        var expectedAfterPostgresRoundTrip = new DateTime(
            pending.UpdatedAt.Ticks - pending.UpdatedAt.Ticks % 10 + 9,
            DateTimeKind.Utc);
        await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            eventId, Approve: true, Reason: null, ExpectedUpdatedAt: expectedAfterPostgresRoundTrip, ReviewerId: OrganizerB));

        var payload = Assert.IsType<EventPublishedIntegrationEvent>(
            Assert.Single(h.Outbox.Written, x => x.EventType == CatalogEventTypes.EventPublished).Payload);
        Assert.Contains(payload.TicketTypes, ticket => ticket.TicketTypeId == activeGaId);
        Assert.Contains(payload.TicketTypes, ticket => ticket.TicketTypeId == activeReservedId);
        Assert.DoesNotContain(payload.TicketTypes, ticket => ticket.TicketTypeId == closedTicket.Id);
    }

    [Fact]
    public async Task Submit_WhenLiveRevisionChangesBeforePublish_PreservesAssignedSnapshotAndSucceeds()
    {
        var (h, eventId, showId, _, _) = await BuildPublishableEventAsync();
        var initialShow = (await h.Repository.GetEventByIdAsync(eventId))!.Shows.Single(s => s.Id == showId);
        var assignedMapVersionId = initialShow.MapVersionId;
        Assert.NotNull(assignedMapVersionId);

        // Live revision của venue thay đổi không ảnh hưởng đến snapshot đã gắn cho show
        h.MapVersions.LiveRevisions[VenueA] = 2;

        var ev = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        Assert.Equal(EventStatus.Published, ev.Status);
        var publishedMsg = Assert.Single(h.Outbox.Written, x => x.EventType == CatalogEventTypes.EventPublished);
        var payload = Assert.IsType<EventPublishedIntegrationEvent>(publishedMsg.Payload);
        Assert.All(payload.TicketTypes, ticket => Assert.Null(ticket.MapVersionId));

        var current = await h.Repository.GetEventByIdAsync(eventId);
        Assert.Equal(EventStatus.Published, current!.Status);
        Assert.Equal(assignedMapVersionId, current.Shows.Single(s => s.Id == showId).MapVersionId);
    }

    [Fact]
    public async Task Submit_DoesNotReadLegacyMapVersions()
    {
        var h = NewHarness();
        var firstVersionId = Guid.NewGuid();
        var secondVersionId = Guid.NewGuid();
        var sectionSnapshot = SeatedSnapshotSection(SectionA1, 100);
        h.MapVersions.Seed(firstVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1, [sectionSnapshot]));
        h.MapVersions.Seed(secondVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1, [sectionSnapshot]));

        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 50));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(
            show.Id, OrganizerA, firstVersionId, OrganizationA));
        await CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 100));

        var assignmentRan = false;
        h.MapVersions.BeforeRead = async versionId =>
        {
            if (versionId != firstVersionId || assignmentRan) return;
            assignmentRan = true;

            // Separate context models the assignment committing after publish
            // preflight but before the final locked publish transaction reloads.
            await Task.Run(async () =>
            {
                await using var otherDb = new CatalogDbContext(
                    new DbContextOptionsBuilder<CatalogDbContext>()
                        .UseInMemoryDatabase(h.DatabaseName)
                        .Options);
                var otherRepository = new CatalogRepository(otherDb);
                await new AssignMapVersionCommandHandler(otherRepository, h.MapVersions).HandleAsync(
                    new AssignMapVersionCommand(show.Id, OrganizerA, secondVersionId, OrganizationA));
            });
        };

        var submitted = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(ev.Id, OrganizerA, OrganizationA));
        var current = await h.Repository.GetEventByShowIdAsync(show.Id);
        var payload = Assert.IsType<EventPublishedIntegrationEvent>(Assert.Single(h.Outbox.Written).Payload);

        Assert.Equal(EventStatus.Published, submitted.Status);
        Assert.False(assignmentRan);
        Assert.Equal(firstVersionId, current!.Shows.Single(s => s.Id == show.Id).MapVersionId);
        Assert.All(payload.TicketTypes, ticket => Assert.Null(ticket.MapVersionId));
    }

    [Fact]
    public async Task Review_WhenLiveRevisionChangesBeforeApproval_PreservesAssignedSnapshotAndSucceeds()
    {
        var (h, eventId, showId, _, _) = await BuildPublishableEventAsync();
        var initialShow = (await h.Repository.GetEventByIdAsync(eventId))!.Shows.Single(s => s.Id == showId);
        var assignedMapVersionId = initialShow.MapVersionId;
        Assert.NotNull(assignedMapVersionId);

        h.Options.AutoApproveEvents = false;
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        Assert.Empty(h.Outbox.Written);

        // Live revision của venue thay đổi không ảnh hưởng đến snapshot đã gắn cho show
        h.MapVersions.LiveRevisions[VenueA] = 2;

        var ev = await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            eventId, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: OrganizerB));

        Assert.Equal(EventStatus.Published, ev.Status);
        var publishedMsg = Assert.Single(h.Outbox.Written, x => x.EventType == CatalogEventTypes.EventPublished);
        var payload = Assert.IsType<EventPublishedIntegrationEvent>(publishedMsg.Payload);
        Assert.All(payload.TicketTypes, ticket => Assert.Null(ticket.MapVersionId));

        var current = await h.Repository.GetEventByIdAsync(eventId);
        Assert.Equal(EventStatus.Published, current!.Status);
        Assert.Equal(assignedMapVersionId, current.Shows.Single(s => s.Id == showId).MapVersionId);
    }

    [Fact]
    public async Task Review_DoesNotReadLegacyMapVersions()
    {
        var h = NewHarness();
        var firstVersionId = Guid.NewGuid();
        var secondVersionId = Guid.NewGuid();
        var sectionSnapshot = SeatedSnapshotSection(SectionA1, 100);
        h.MapVersions.Seed(firstVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1, [sectionSnapshot]));
        h.MapVersions.Seed(secondVersionId, new VenueMapDto(
            VenueA, null, 0, null, 1, [sectionSnapshot]));

        var ev = await CreateEvent(h).HandleAsync(NewOfflineCommand(OrganizerA, h.Banner(), VenueA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(
            ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 50));
        await AssignMapVersion(h).HandleAsync(new AssignMapVersionCommand(
            show.Id, OrganizerA, firstVersionId, OrganizationA));
        await CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 100));
        h.Options.AutoApproveEvents = false;
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(ev.Id, OrganizerA, OrganizationA));

        var assignmentRan = false;
        h.MapVersions.BeforeRead = async versionId =>
        {
            if (versionId != firstVersionId || assignmentRan) return;
            assignmentRan = true;
            await Task.Run(async () =>
            {
                await using var otherDb = new CatalogDbContext(
                    new DbContextOptionsBuilder<CatalogDbContext>()
                        .UseInMemoryDatabase(h.DatabaseName)
                        .Options);
                await new AssignMapVersionCommandHandler(new CatalogRepository(otherDb), h.MapVersions).HandleAsync(
                    new AssignMapVersionCommand(show.Id, OrganizerA, secondVersionId, OrganizationA));
            });
        };

        await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            ev.Id, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: OrganizerB));
        var current = await h.Repository.GetEventByShowIdAsync(show.Id);
        var payload = Assert.IsType<EventPublishedIntegrationEvent>(Assert.Single(h.Outbox.Written).Payload);

        Assert.False(assignmentRan);
        Assert.Equal(firstVersionId, current!.Shows.Single(s => s.Id == show.Id).MapVersionId);
        Assert.All(payload.TicketTypes, ticket => Assert.Null(ticket.MapVersionId));
    }

    [Fact]
    public async Task Submit_WhenManualReviewFlagOff_StaysPendingReview_NoOutbox()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        h.Options.AutoApproveEvents = false;

        var ev = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        Assert.Equal(EventStatus.PendingReview, ev.Status);
        Assert.Null(ev.ApprovedAt);
        Assert.Empty(h.Outbox.Written); // chưa publish — chưa phát integration event
    }

    [Fact]
    public async Task ManualReview_ApprovePublishes_AndRejectRequiresReason()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        h.Options.AutoApproveEvents = false;
        var pending = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        var expectedAfterPostgresRoundTrip = new DateTime(
            pending.UpdatedAt.Ticks - pending.UpdatedAt.Ticks % 10 + 9,
            DateTimeKind.Utc);

        var approved = await ReviewEvent(h).HandleAsync(
            new ReviewEventCommand(eventId, Approve: true, Reason: null, ExpectedUpdatedAt: expectedAfterPostgresRoundTrip, ReviewerId: OrganizerB));
        Assert.Equal(EventStatus.Published, approved.Status);
        var publishedMessage = Assert.Single(h.Outbox.Written, x => x.EventType == "catalog.event.published");
        var publishedPayload = Assert.IsType<EventPublishedIntegrationEvent>(publishedMessage.Payload);
        var publishedEvent = await h.Repository.GetEventByIdAsync(eventId, default);
        var publishedVersionId = publishedEvent!.Shows.Single().MapVersionId;
        Assert.All(publishedPayload.TicketTypes, ticket => Assert.Null(ticket.MapVersionId));
        Assert.Contains(h.Audit.Entries, x => x.Action == "catalog.event.approve" && x.ActorUserId == OrganizerB);

        var (h2, eventId2, _, _, _) = await BuildPublishableEventAsync();
        h2.Options.AutoApproveEvents = false;
        await SubmitEvent(h2).HandleAsync(new SubmitEventCommand(eventId2, OrganizerA, OrganizationA));
        await Assert.ThrowsAsync<ValidationException>(() => ReviewEvent(h2).HandleAsync(
            new ReviewEventCommand(eventId2, Approve: false, Reason: "", ExpectedUpdatedAt: null, ReviewerId: OrganizerB)));
        var rejected = await ReviewEvent(h2).HandleAsync(
            new ReviewEventCommand(eventId2, Approve: false, Reason: "Missing tax document", ExpectedUpdatedAt: null, ReviewerId: OrganizerB));
        Assert.Equal(EventStatus.Draft, rejected.Status);
        var rejectMessage = Assert.Single(h2.Outbox.Written, x => x.EventType == CatalogEventTypes.EventRejected);
        var payload = Assert.IsType<EventRejectedIntegrationEvent>(rejectMessage.Payload);
        Assert.Equal("Missing tax document", payload.Reason);
        Assert.Equal(OrganizerB, payload.ReviewerId);
        Assert.Contains(h2.Audit.Entries, x => x.Action == "catalog.event.reject" && x.ActorUserId == OrganizerB);
    }

    [Fact]
    public async Task Review_OnlyPendingReviewCanBeReviewed()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));

        var ex = await Assert.ThrowsAsync<ConflictException>(() => ReviewEvent(h).HandleAsync(
            new ReviewEventCommand(ev.Id, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: OrganizerB)));

        Assert.Equal(BusinessErrorCodes.EventNotPublishable, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task Review_ApproveWithIsFeatured_PublishesAsFeatured()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        h.Options.AutoApproveEvents = false;
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var reviewed = await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            eventId, Approve: true, Reason: null, ExpectedUpdatedAt: null,
            ReviewerId: OrganizerB, IsFeatured: true));

        Assert.Equal(EventStatus.Published, reviewed.Status);
        Assert.True(reviewed.IsFeatured);
    }

    [Fact]
    public async Task Review_ApproveWithoutIsFeatured_KeepsCurrentFlag()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        var aggregate = await h.Repository.GetEventByIdAsync(eventId);
        aggregate!.SetFeatured(true);
        await h.Repository.SaveChangesAsync();

        h.Options.AutoApproveEvents = false;
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        var reviewed = await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            eventId, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: OrganizerB));

        Assert.Equal(EventStatus.Published, reviewed.Status);
        Assert.True(reviewed.IsFeatured);
    }

    [Fact]
    public async Task Review_Reject_IgnoresIsFeatured()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        h.Options.AutoApproveEvents = false;
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var reviewed = await ReviewEvent(h).HandleAsync(new ReviewEventCommand(
            eventId, Approve: false, Reason: "Thiếu thông tin", ExpectedUpdatedAt: null,
            ReviewerId: OrganizerB, IsFeatured: true));

        Assert.Equal(EventStatus.Draft, reviewed.Status);
        Assert.False(reviewed.IsFeatured);
    }

    [Fact]
    public async Task Submit_AlreadyPublished_Conflicts()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA)));

        Assert.Equal(BusinessErrorCodes.EventAlreadyPublished, ex.ErrorCode);
    }

    [Fact]
    public async Task Submit_IncompleteEvent_Rejects_NoOutbox()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        // không Show, không TicketType

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            SubmitEvent(h).HandleAsync(new SubmitEventCommand(ev.Id, OrganizerA, OrganizationA)));

        Assert.Equal(BusinessErrorCodes.EventNotPublishable, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    // ======================= 6. Public visibility =======================

    [Fact]
    public async Task PublicQueries_HideDraft_ShowPublished()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();

        // Draft — public không thấy
        await Assert.ThrowsAsync<NotFoundException>(() => PublicQueries(h).GetPublicEventAsync(eventId));
        Assert.DoesNotContain(await PublicQueries(h).GetPublicEventsAsync(), e => e.Id == eventId);

        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        // Published — public thấy
        var pub = await PublicQueries(h).GetPublicEventAsync(eventId);
        Assert.Equal(EventStatus.Published, pub.Status);
        Assert.Contains(await PublicQueries(h).GetPublicEventsAsync(), e => e.Id == eventId);
    }

    [Fact]
    public async Task PublicQueries_UseWhitelistDto_WithoutPrivateFields()
    {
        var h = NewHarness();
        var banner = h.Banner();
        var ev = await CreateEvent(h).HandleAsync(new CreateEventCommand(
            Title: "Private data check", Description: "desc", CategorySlugs: ["live-music"], Mode: EventMode.Online, VenueId: null, BannerMediaId: banner, BannerMobileMediaId: null,
            DeliveryMode: null, RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null,
            BankName: "Bank", BankAccountNumber: "123456", BankAccountHolder: "Holder", BankBranch: "Branch",
            OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null, OrganizerId: OrganizerA, StartAt: EvStart, EndAt: EvEnd, OrganizationId: OrganizationA));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA));
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(ev.Id, OrganizerA, OrganizationA));

        var json = JsonSerializer.Serialize(await PublicQueries(h).GetPublicEventAsync(ev.Id));
        Assert.DoesNotContain("bankName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bankAccount", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("organizerId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("updatedAt", json, StringComparison.OrdinalIgnoreCase);
    }

    // ======================= 7. Cancel & Close (outbox integration events) =======================

    [Fact]
    public async Task CancelEvent_WritesEventCancelledOutbox()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        var before = h.Outbox.Written.Count;

        var ev = await CancelEvent(h).HandleAsync(new CancelEventCommand(eventId, OrganizerA, "Weather", OrganizationA));

        Assert.Equal(EventStatus.Cancelled, ev.Status);
        Assert.Equal(before + 1, h.Outbox.Written.Count);
        var msg = h.Outbox.Written[^1];
        Assert.Equal("catalog.event.cancelled", msg.EventType);
        var payload = Assert.IsType<EventCancelledIntegrationEvent>(msg.Payload);
        Assert.Equal(eventId, payload.EventId);
        Assert.Equal("Weather", payload.Reason);
    }

    [Fact]
    public async Task CancelEvent_RejectsStaleVersionAndBlankReason_AndCarriesNotifyBuyers()
    {
        var (h, eventId, _, _, _) = await BuildPublishableEventAsync();
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));
        var current = (await h.Repository.GetEventForOrganizerAsync(eventId, OrganizerA, OrganizationA))!.UpdatedAt;
        var before = h.Outbox.Written.Count;

        var stale = await Assert.ThrowsAsync<ConflictException>(() => CancelEvent(h).HandleAsync(
            new CancelEventCommand(eventId, OrganizerA, "Weather", OrganizationA, ExpectedUpdatedAt: current.AddSeconds(-1))));
        Assert.Equal(BusinessErrorCodes.InvalidEventStatusTransition, stale.ErrorCode);
        await Assert.ThrowsAsync<ValidationException>(() => CancelEvent(h).HandleAsync(
            new CancelEventCommand(eventId, OrganizerA, "   ", OrganizationA)));
        Assert.Equal(before, h.Outbox.Written.Count);

        var ev = await CancelEvent(h).HandleAsync(new CancelEventCommand(
            eventId, OrganizerA, "  Weather  ", OrganizationA, ExpectedUpdatedAt: current, NotifyBuyers: false));

        Assert.Equal(EventStatus.Cancelled, ev.Status);
        Assert.Equal("Weather", ev.CancelReason);
        var payload = Assert.IsType<EventCancelledIntegrationEvent>(h.Outbox.Written[^1].Payload);
        Assert.False(payload.NotifyBuyers);
    }

    [Fact]
    public void EventCancelledPayload_WithoutNotifyBuyers_DefaultsToNotify()
    {
        var payload = System.Text.Json.JsonSerializer.Deserialize<EventCancelledIntegrationEvent>(
            """{"eventId":"00000000-0000-0000-0000-000000000001","reason":"x","occurredAt":"2026-12-24T00:00:00Z"}""",
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.True(payload!.NotifyBuyers);
    }

    [Fact]
    public async Task CloseTicketType_WritesTicketTypeClosedOutbox()
    {
        var (h, eventId, _, gaId, _) = await BuildPublishableEventAsync();
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var tt = await CloseTicketType(h).HandleAsync(new CloseTicketTypeCommand(gaId, OrganizerA, OrganizationA));

        Assert.Equal(TicketTypeStatus.Closed, tt.Status);
        var msg = Assert.Single(h.Outbox.Written, m => m.EventType == "catalog.tickettype.closed");
        var payload = Assert.IsType<TicketTypeClosedIntegrationEvent>(msg.Payload);
        Assert.Equal(gaId, payload.TicketTypeId);
    }

    [Fact]
    public async Task CancelShow_WritesShowCancelledOutbox()
    {
        var (h, eventId, showId, _, _) = await BuildPublishableEventAsync();
        await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        var show = await CancelShow(h).HandleAsync(new CancelShowCommand(showId, OrganizerA, "venue issue", OrganizationA));

        Assert.Equal(ShowStatus.Cancelled, show.Status);
        var msg = Assert.Single(h.Outbox.Written, m => m.EventType == "catalog.show.cancelled");
        var payload = Assert.IsType<ShowCancelledIntegrationEvent>(msg.Payload);
        Assert.Equal(showId, payload.ShowId);
        Assert.Equal(eventId, payload.EventId);
    }

    // ======================= 8. Persistence round-trip (repository) =======================

    [Fact]
    public async Task Repository_LoadsAggregateByShowAndTicketType()
    {
        var (h, eventId, showId, gaId, reservedId) = await BuildPublishableEventAsync();

        // GetEventByShowIdAsync — tải kèm Shows + TicketTypes
        var byShow = await h.Repository.GetEventByShowIdAsync(showId);
        Assert.NotNull(byShow);
        Assert.Equal(eventId, byShow!.Id);
        Assert.Single(byShow.Shows);
        Assert.Equal(2, byShow.Shows[0].TicketTypes.Count);

        // GetEventByTicketTypeIdAsync
        var byGa = await h.Repository.GetEventByTicketTypeIdAsync(gaId);
        Assert.NotNull(byGa);
        Assert.Equal(eventId, byGa!.Id);
        var byReserved = await h.Repository.GetEventByTicketTypeIdAsync(reservedId);
        Assert.NotNull(byReserved);
        Assert.Equal(eventId, byReserved!.Id);

        // GetEventForOrganizerAsync — chỉ organizer sở hữu
        Assert.NotNull(await h.Repository.GetEventForOrganizerAsync(eventId, OrganizerA, OrganizationA));
        Assert.Null(await h.Repository.GetEventForOrganizerAsync(eventId, OrganizerB, OrganizationA));
    }
}
