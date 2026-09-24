using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Contracts.IntegrationEvents;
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
        var db = new CatalogDbContext(
            new DbContextOptionsBuilder<CatalogDbContext>()
                .UseInMemoryDatabase($"catalog-tests-{Guid.NewGuid():N}")
                .Options);
        db.EventCategories.AddRange(CategoryCatalog.All.Select((category, index) =>
            EventCategory.Create(category.Slug, category.Name, index)));
        db.SaveChanges();
        return new CatalogTestHarness(new CatalogRepository(db));
    }

    private static CreateEventCommandHandler CreateEvent(CatalogTestHarness h)
        => new(h.Repository, h.Media, NullLogger<CreateEventCommandHandler>.Instance);

    private static UpdateEventCommandHandler UpdateEvent(CatalogTestHarness h)
        => new(h.Repository, h.Media, NullLogger<UpdateEventCommandHandler>.Instance);

    private static SubmitEventCommandHandler SubmitEvent(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, h.Options, NullLogger<SubmitEventCommandHandler>.Instance);

    private static ReviewEventCommandHandler ReviewEvent(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, h.Audit);

    private static CancelEventCommandHandler CancelEvent(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, NullLogger<CancelEventCommandHandler>.Instance);

    private static CreateShowCommandHandler CreateShow(CatalogTestHarness h)
        => new(h.Repository, NullLogger<CreateShowCommandHandler>.Instance);

    private static CancelShowCommandHandler CancelShow(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, NullLogger<CancelShowCommandHandler>.Instance);

    private static CreateTicketTypeCommandHandler CreateTicketType(CatalogTestHarness h)
        => new(h.Repository, h.SeatMap, h.Media, NullLogger<CreateTicketTypeCommandHandler>.Instance);

    private static CloseTicketTypeCommandHandler CloseTicketType(CatalogTestHarness h)
        => new(h.Repository, h.Outbox, NullLogger<CloseTicketTypeCommandHandler>.Instance);

    private static PublicEventQueries PublicQueries(CatalogTestHarness h) => new(h.Repository);
    private static OrganizerEventQueries OrganizerQueries(CatalogTestHarness h) => new(h.Repository);

    private static CreateEventCommand NewCreateCommand(Guid organizer, Guid banner, Guid? clientId = null) =>
        new(Title: "Rock Fest", Description: "desc", CategorySlugs: ["live-music"], Mode: EventMode.Online, VenueId: null, BannerMediaId: banner, BannerMobileMediaId: null, DeliveryMode: null, RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null, BankName: null, BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
            OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
            OrganizerId: organizer, StartAt: EvStart, EndAt: EvEnd,
            OrganizationId: OrganizationA, ClientId: clientId);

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
    public async Task CreateTicketType_Reserved_UnknownSection_Rejects()
    {
        var h = NewHarness();
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, section: Guid.NewGuid(), capacity: 10)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionNotFound, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateTicketType_Reserved_CapacityExceedsSection_Rejects()
    {
        var h = NewHarness();
        h.SeatMap.SeedSection(SectionA1, capacity: 100);
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 101)));

        Assert.Equal(BusinessErrorCodes.SeatMapSectionCapacityExceeded, ex.ErrorCode);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateTicketType_Reserved_ValidCapacity_Succeeds()
    {
        var h = NewHarness();
        h.SeatMap.SeedSection(SectionA1, capacity: 100);
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));

        var tt = await CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 80));

        Assert.Equal(SectionA1, tt.SeatMapSectionId);
        Assert.Equal(80, tt.Capacity);
        Assert.Empty(h.Outbox.Written);
    }

    [Fact]
    public async Task CreateTicketType_OnlineEvent_RejectsSectionBelongingToVenue()
    {
        var h = NewHarness();
        h.SeatMap.SeedSection(SectionA1, capacity: 100, venueId: Guid.NewGuid());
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

    private async Task<(CatalogTestHarness H, Guid EventId, Guid ShowId, Guid GaId, Guid ReservedId)> BuildPublishableEventAsync()
    {
        var h = NewHarness();
        h.SeatMap.SeedSection(SectionA1, capacity: 100);
        var ev = await CreateEvent(h).HandleAsync(NewCreateCommand(OrganizerA, h.Banner()));
        var show = await CreateShow(h).HandleAsync(new CreateShowCommand(ev.Id, OrganizerA, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: OrganizationA));
        var ga = await CreateTicketType(h).HandleAsync(NewGaCommand(show.Id, OrganizerA, capacity: 50));
        var reserved = await CreateTicketType(h).HandleAsync(NewReservedCommand(show.Id, OrganizerA, SectionA1, capacity: 80));
        return (h, ev.Id, show.Id, ga.Id, reserved.Id);
    }

    [Fact]
    public async Task Submit_PublishesEvent_AndWritesEventPublishedOutbox()
    {
        var (h, eventId, _, gaId, reservedId) = await BuildPublishableEventAsync();
        Assert.Empty(h.Outbox.Written); // trước submit — không có outbox

        var ev = await SubmitEvent(h).HandleAsync(new SubmitEventCommand(eventId, OrganizerA, OrganizationA));

        Assert.Equal(EventStatus.Published, ev.Status);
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
        Assert.Single(h.Outbox.Written, x => x.EventType == "catalog.event.published");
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
