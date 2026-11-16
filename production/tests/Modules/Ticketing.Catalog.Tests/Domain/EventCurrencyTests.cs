using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Money;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// Ràng buộc tiền tệ của Event aggregate.
///
/// <para>Điểm cốt lõi: <c>TicketType</c> KHÔNG lưu currency — nó thừa kế từ event sở hữu.
/// Nhờ vậy "hai hạng vé cùng sự kiện khác tiền tệ" không phải trạng thái có thể tồn tại
/// rồi phải validate, mà là trạng thái không biểu diễn được.</para>
/// </summary>
public class EventCurrencyTests
{
    private static readonly DateTime StartAt = new(2030, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EndAt = StartAt.AddDays(30);
    private static readonly Guid Organizer = Guid.NewGuid();

    private static Event NewDraft(string? currency = null) => Event.Create(
        title: "Rock Fest",
        description: "Desc",
        category: "Music",
        mode: EventMode.Online,
        venueId: null,
        bannerMediaId: Guid.NewGuid(),
        bannerMobileMediaId: null,
        deliveryMode: null,
        refundPolicy: null,
        supportContactName: null,
        supportContactPhone: null,
        seoKeywords: null,
        bankName: null,
        bankAccountNumber: null,
        bankAccountHolder: null,
        bankBranch: null,
        organizerName: null,
        organizerInfo: null,
        organizerLogoMediaId: null,
        organizerId: Organizer,
        startAt: StartAt,
        endAt: EndAt,
        now: StartAt.AddDays(-40),
        currency: currency);

    private static void Update(Event ev, string? currency) => ev.UpdateDetails(
        title: "Rock Fest",
        description: "Desc",
        category: "Music",
        mode: EventMode.Online,
        venueId: null,
        bannerMediaId: Guid.NewGuid(),
        bannerMobileMediaId: null,
        deliveryMode: null,
        refundPolicy: null,
        supportContactName: null,
        supportContactPhone: null,
        seoKeywords: null,
        bankName: null,
        bankAccountNumber: null,
        bankAccountHolder: null,
        bankBranch: null,
        organizerName: null,
        organizerInfo: null,
        organizerLogoMediaId: null,
        startAt: StartAt,
        endAt: EndAt,
        now: StartAt.AddDays(-39),
        currency: currency);

    [Fact]
    public void Create_WithoutCurrency_DefaultsToUsd()
    {
        Assert.Equal(CurrencyCatalog.DefaultCode, NewDraft().Currency);
        Assert.Equal("USD", NewDraft().Currency);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_BlankCurrency_DefaultsToUsd(string? blank)
    {
        Assert.Equal("USD", NewDraft(blank).Currency);
    }

    [Theory]
    [InlineData("VND")]
    [InlineData("USD")]
    [InlineData("EUR")]
    [InlineData("GBP")]
    public void Create_WithSupportedCurrency_PersistsThatCurrency(string code)
    {
        Assert.Equal(code, NewDraft(code).Currency);
    }

    [Theory]
    [InlineData("usd")]
    [InlineData("Usd")]
    [InlineData(" USD ")]
    public void Create_NormalizesCurrency_CaseAndPaddingInsensitive(string code)
    {
        Assert.Equal("USD", NewDraft(code).Currency);
    }

    [Theory]
    [InlineData("JPY")]   // 0 chữ số — qua adapter PayPal (nhân /100) sẽ sai 100 lần
    [InlineData("KRW")]   // 0 chữ số — cùng lý do
    [InlineData("BTC")]
    [InlineData("NOT-A-CURRENCY")]
    public void Create_WithUnsupportedCurrency_Throws_AndNeverFallsBackToVnd(string code)
    {
        // Nguy hiểm nhất là "âm thầm thành VND": người tổ chức nghĩ đang bán USD.
        var ex = Assert.Throws<ArgumentException>(() => NewDraft(code));
        Assert.Contains(code.Trim(), ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UpdateDetails_WithSameCurrency_KeepsIt()
    {
        var ev = NewDraft("USD");
        Update(ev, "USD");

        Assert.Equal("USD", ev.Currency);
    }

    [Fact]
    public void UpdateDetails_WithoutCurrency_KeepsTheCurrentOne()
    {
        // Omit nghĩa là "không đổi", KHÔNG phải "reset về VND" — nếu không thì mọi lần
        // sửa tiêu đề của sự kiện USD sẽ âm thầm đổi đơn vị tiền.
        var ev = NewDraft("USD");
        Update(ev, currency: null);

        Assert.Equal("USD", ev.Currency);
    }

    [Fact]
    public void UpdateDetails_CanChangeCurrency_OnADraft()
    {
        var ev = NewDraft();
        Update(ev, "EUR");

        Assert.Equal("EUR", ev.Currency);
    }

    [Fact]
    public void UpdateDetails_WithUnsupportedCurrency_Throws_AndLeavesTheOldValue()
    {
        var ev = NewDraft("USD");
        Assert.Throws<ArgumentException>(() => Update(ev, "JPY"));

        // Aggregate phải nguyên vẹn sau khi ném — handler bắt lỗi rồi trả 400.
        Assert.Equal("USD", ev.Currency);
    }

    [Fact]
    public void TicketTypes_InheritTheEventCurrency_SoMixedCurrencyIsUnrepresentable()
    {
        var ev = NewDraft("GBP");
        var show = ev.AddShow(StartAt.AddDays(1), StartAt.AddDays(2), now: StartAt.AddDays(-40));
        show.AddTicketType(
            seatMapSectionId: null,
            name: "GA",
            price: 25.50m,
            capacity: 50,
            minPerOrder: 1,
            maxPerOrder: 10,
            description: null,
            imageMediaId: null,
            saleStartAt: StartAt.AddDays(-39),
            saleEndAt: StartAt.AddDays(20),
            now: StartAt.AddDays(-40));

        // TicketType không có property currency — mọi hạng vé đều theo event.
        Assert.Single(show.TicketTypes);
        Assert.Null(typeof(TicketType).GetProperty("Currency"));
        Assert.Equal(25.50m, show.TicketTypes.Single().Price);
        Assert.Equal("GBP", ev.Currency);
    }
}
