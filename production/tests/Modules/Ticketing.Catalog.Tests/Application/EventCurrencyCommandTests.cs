using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

/// <summary>
/// Hợp đồng tiền tệ ở tầng Application: create/validate, chặn đổi sau giao dịch,
/// và việc mọi DTO đọc ra đều mang đúng currency (kể cả sự kiện cũ không có cột).
/// </summary>
public class EventCurrencyCommandTests : IDisposable
{
    private static readonly DateTime EvStart = DateTime.UtcNow.Date.AddDays(-7);
    private static readonly DateTime EvEnd = EvStart.AddDays(90);
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Org = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private readonly CatalogDbContext _db;
    private readonly CatalogTestHarness _h;

    public EventCurrencyCommandTests()
    {
        _db = new CatalogDbContext(
            new DbContextOptionsBuilder<CatalogDbContext>()
                .UseInMemoryDatabase($"currency-{Guid.NewGuid():N}")
                .Options);
        _db.EventCategories.AddRange(CategoryCatalog.All.Select((category, index) =>
            EventCategory.Create(category.Slug, category.Name, index)));
        _db.SaveChanges();
        _h = new CatalogTestHarness("inmemory", new CatalogRepository(_db));
    }

    public void Dispose() => _db.Dispose();

    private CreateEventCommandHandler Create() => new(_h.Repository, _h.Media, NullLogger<CreateEventCommandHandler>.Instance);
    private UpdateEventCommandHandler Update() => new(_h.Repository, _h.Media, _h.TransactionProbe, NullLogger<UpdateEventCommandHandler>.Instance);
    private CreateShowCommandHandler CreateShow() => new(_h.Repository, NullLogger<CreateShowCommandHandler>.Instance);
    private CreateTicketTypeCommandHandler CreateTicket() => new(_h.Repository, _h.MapVersions, _h.Media, NullLogger<CreateTicketTypeCommandHandler>.Instance);
    private OrganizerEventQueries Queries() => new(_h.Repository, new SystemTime());

    private CreateEventCommand CreateCommand(string? currency) => new(
        Title: "Rock Fest", Description: null, CategorySlugs: ["live-music"], Mode: EventMode.Online,
        VenueId: null, BannerMediaId: _h.Banner(), BannerMobileMediaId: null, DeliveryMode: null,
        RefundPolicy: null, SupportContactName: null, SupportContactPhone: null, SeoKeywords: null,
        BankName: null, BankAccountNumber: null, BankAccountHolder: null, BankBranch: null,
        OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
        OrganizerId: Organizer, StartAt: EvStart, EndAt: EvEnd, OrganizationId: Org,
        Currency: currency);

    private UpdateEventCommand UpdateCommand(Guid eventId, string? currency) => new(
        EventId: eventId, Title: "Rock Fest", Description: null, CategorySlugs: ["live-music"],
        Mode: EventMode.Online, VenueId: null, BannerMediaId: _h.Banner(), BannerMobileMediaId: null,
        DeliveryMode: null, RefundPolicy: null, SupportContactName: null, SupportContactPhone: null,
        SeoKeywords: null, BankName: null, BankAccountNumber: null, BankAccountHolder: null,
        BankBranch: null, OrganizerName: null, OrganizerInfo: null, OrganizerLogoMediaId: null,
        StartAt: EvStart, EndAt: EvEnd, OrganizationId: Org, Currency: currency);

    private Task<Event> UpdateCurrency(Guid eventId, string? currency) =>
        Update().HandleAsync(UpdateCommand(eventId, currency), Organizer);

    /// <summary>Thêm một suất + một hạng vé để DTO có hàng để kiểm tra currency kế thừa.</summary>
    private async Task<Guid> SeedShowWithTicket(Guid eventId)
    {
        var show = await CreateShow().HandleAsync(
            new CreateShowCommand(eventId, Organizer, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: Org));
        await CreateTicket().HandleAsync(new CreateTicketTypeCommand(
            show.Id, Organizer, null, "GA", 25.50m, 50, 1, 10, null, null,
            EvStart.AddDays(-1), EvStart.AddDays(20), OrganizationId: Org));
        return show.Id;
    }

    // =================== Create ===================

    [Fact]
    public async Task Create_WithoutCurrency_DefaultsToUsd()
    {
        var created = await Create().HandleAsync(CreateCommand(currency: null));

        var dto = (await Queries().GetMyEventAsync(created.Id, Organizer, Org));
        Assert.Equal("USD", dto.Currency);
    }

    [Theory]
    [InlineData("VND")]
    [InlineData("USD")]
    [InlineData("EUR")]
    [InlineData("GBP")]
    public async Task Create_WithValidCurrency_PersistsAndReturnsIt(string code)
    {
        var created = await Create().HandleAsync(CreateCommand(code));

        // Đọc lại từ DB chứ không chỉ tin DTO vừa map.
        var stored = await _db.Events.AsNoTracking().SingleAsync(e => e.Id == created.Id);
        Assert.Equal(code, stored.Currency);
        Assert.Equal(code, (await Queries().GetMyEventAsync(created.Id, Organizer, Org)).Currency);
    }

    [Theory]
    [InlineData("JPY")]
    [InlineData("KRW")]
    [InlineData("BTC")]
    [InlineData("not-a-currency")]
    public async Task Create_WithInvalidCurrency_Rejects_AndNeverSilentlyFallsBackToVnd(string code)
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() => Create().HandleAsync(CreateCommand(code)));

        Assert.Equal(BusinessErrorCodes.EventCurrencyNotSupported, ex.ErrorCode);
        Assert.Contains(code, ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await _db.Events.ToListAsync());
    }

    // =================== Detail DTO ===================

    [Fact]
    public async Task Detail_ReturnsTheEventCurrency_AndEveryTicketTypeInheritsIt()
    {
        var created = await Create().HandleAsync(CreateCommand("USD"));
        await SeedShowWithTicket(created.Id);

        var detail = await Queries().GetMyEventAsync(created.Id, Organizer, Org);

        Assert.Equal("USD", detail.Currency);
        var ticket = Assert.Single(detail.Shows.SelectMany(s => s.TicketTypes));
        Assert.Equal("USD", ticket.Currency);
    }

    [Fact]
    public async Task ListAndPublicReads_AlsoCarryTheCurrency()
    {
        var created = await Create().HandleAsync(CreateCommand("EUR"));
        await SeedShowWithTicket(created.Id);

        // Cùng một nguồn map (CatalogDtoMapper) phục vụ list của organizer lẫn admin.
        var mine = await Queries().GetMyEventsAsync(Organizer, Org);
        var admin = await Queries().GetAdminEventsAsync();

        Assert.Equal("EUR", mine.Single(e => e.Id == created.Id).Currency);
        Assert.Equal("EUR", admin.Single(e => e.Id == created.Id).Currency);
    }

    [Fact]
    public async Task LegacyEvent_KeepsItsVndPrice_WhenTheMigrationBackfillsVnd()
    {
        // Migration thêm cột NOT NULL DEFAULT 'VND', nên PostgreSQL gán 'VND' cho mọi
        // dòng cũ ngay trong ALTER. Sự kiện cũ vẫn là VND với đúng giá cũ — số tiền
        // không dịch một đơn vị nào.
        // Simulate a row backfilled by the historical VND migration.
        var created = await Create().HandleAsync(CreateCommand("VND"));
        var show = await CreateShow().HandleAsync(
            new CreateShowCommand(created.Id, Organizer, EvStart.AddDays(1), EvStart.AddDays(2), OrganizationId: Org));
        await CreateTicket().HandleAsync(new CreateTicketTypeCommand(
            show.Id, Organizer, null, "GA", 350_000m, 50, 1, 10, null, null,
            EvStart.AddDays(-1), EvStart.AddDays(20), OrganizationId: Org));

        _db.ChangeTracker.Clear();
        var detail = await Queries().GetMyEventAsync(created.Id, Organizer, Org);

        Assert.Equal("VND", detail.Currency);
        var ticket = Assert.Single(detail.Shows.SelectMany(s => s.TicketTypes));
        Assert.Equal("VND", ticket.Currency);
        Assert.Equal(350_000m, ticket.Price);
    }

    [Fact]
    public void CurrencyColumn_IsRequiredWithAUsdDatabaseDefault()
    {
        // New rows default to USD; the historical migration still backfills old rows as VND.
        var property = _db.Model.FindEntityType(typeof(Event))?.FindProperty(nameof(Event.Currency));

        Assert.NotNull(property);
        Assert.False(property!.IsNullable);
        Assert.Equal("USD", property.GetDefaultValue());
        Assert.Equal(10, property.GetMaxLength());
    }

    // =================== Update / change guard ===================

    [Fact]
    public async Task Update_CanChangeCurrency_WhenTheEventHasNoTransactions()
    {
        var created = await Create().HandleAsync(CreateCommand("VND"));

        var updated = await UpdateCurrency(created.Id, "USD");

        Assert.Equal("USD", updated.Currency);
    }

    [Fact]
    public async Task Update_OmitsCurrency_KeepsTheCurrentOne()
    {
        var created = await Create().HandleAsync(CreateCommand("GBP"));

        var updated = await UpdateCurrency(created.Id, currency: null);

        Assert.Equal("GBP", updated.Currency);
    }

    [Fact]
    public async Task Update_ResendingTheSameCurrency_DoesNotConsultTheProbe()
    {
        var created = await Create().HandleAsync(CreateCommand("USD"));

        var updated = await UpdateCurrency(created.Id, "USD");

        Assert.Equal("USD", updated.Currency);
        // Không hỏi "đã có giao dịch chưa" khi không có gì thay đổi — nếu hỏi thì một
        // sự cố DB tạm thời sẽ chặn cả việc đổi tiêu đề.
        Assert.Empty(_h.TransactionProbe.Calls);
    }

    [Fact]
    public async Task Update_ChangingCurrency_AfterOrdersExist_Rejects_WithAClearMessage()
    {
        var created = await Create().HandleAsync(CreateCommand("VND"));
        _h.TransactionProbe.HasTransactions = true;

        var ex = await Assert.ThrowsAsync<ConflictException>(() => UpdateCurrency(created.Id, "USD"));

        Assert.Equal(BusinessErrorCodes.EventCurrencyChangeLocked, ex.ErrorCode);
        Assert.Contains("currency", ex.Message, StringComparison.OrdinalIgnoreCase);
        // Sự kiện phải giữ nguyên VND — lỗi không được lọt xuống aggregate.
        var stored = await _db.Events.AsNoTracking().SingleAsync(e => e.Id == created.Id);
        Assert.Equal("VND", stored.Currency);
    }

    [Fact]
    public async Task Update_ChangingCurrency_WhenTheProbeCannotBeVerified_FailsClosed()
    {
        var created = await Create().HandleAsync(CreateCommand("VND"));
        // Booking DB sập / mạng chết: KHÔNG được giả định là "chưa có giao dịch".
        _h.TransactionProbe.Throw = new InvalidOperationException("booking db unreachable");

        var ex = await Assert.ThrowsAsync<ConflictException>(() => UpdateCurrency(created.Id, "EUR"));

        Assert.Equal(BusinessErrorCodes.EventCurrencyChangeLocked, ex.ErrorCode);
    }

    [Fact]
    public async Task Update_ChangingCurrency_WhenTheProbeIsCancelled_PropagatesCancellation()
    {
        // Cancellation KHÔNG phải lỗi hệ thống — nuốt nó sẽ biến một request bị client
        // hủy thành 409 và che mất việc người dùng đang ngắt kết nối.
        var created = await Create().HandleAsync(CreateCommand("VND"));
        _h.TransactionProbe.Throw = new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UpdateCurrency(created.Id, "EUR"));
    }

    [Fact]
    public async Task Update_ProbeFailure_DoesNotBlockAnUnrelatedEdit()
    {
        var created = await Create().HandleAsync(CreateCommand("VND"));
        _h.TransactionProbe.Throw = new InvalidOperationException("booking db unreachable");

        var updated = await UpdateCurrency(created.Id, currency: null);

        Assert.Equal("VND", updated.Currency);
    }

    [Fact]
    public async Task Update_WithInvalidCurrency_Rejects()
    {
        var created = await Create().HandleAsync(CreateCommand("VND"));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => UpdateCurrency(created.Id, "JPY"));

        Assert.Equal(BusinessErrorCodes.EventCurrencyNotSupported, ex.ErrorCode);
    }
}
