using Ticketing.Core.Money;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// <c>CurrencyCatalog</c> là nguồn sự thật duy nhất cho tiền tệ và độ chính xác —
/// cùng bộ quy tắc mà Booking dùng để quy đổi minor unit và Payment dùng để từ chối
/// provider không hỗ trợ. Ở đây khóa lại hợp đồng đó bằng test.
/// </summary>
public class CurrencyCatalogTests
{
    [Fact]
    public void DefaultCode_IsVnd()
    {
        Assert.Equal("VND", CurrencyCatalog.DefaultCode);
    }

    [Fact]
    public void Supported_ContainsOnlyProviderCompatibleCurrencies()
    {
        // VNPay chỉ nhận VND; adapter PayPal nhân/chia cứng 100 nên chỉ đúng với loại
        // 2 chữ số thập phân. Danh sách này CỐ Ý hẹp — mở rộng nó cần sửa cả hai bên.
        Assert.Equal(new[] { "VND", "USD", "EUR", "GBP" }, CurrencyCatalog.Supported.Select(c => c.Code));
    }

    [Theory]
    [InlineData("VND", 0)]
    [InlineData("USD", 2)]
    [InlineData("EUR", 2)]
    [InlineData("GBP", 2)]
    public void MinorUnitDigits_MatchIso4217(string code, int expected)
    {
        Assert.Equal(expected, CurrencyCatalog.MinorUnitDigits(code));
    }

    [Theory]
    [InlineData("vnd")]
    [InlineData("usd")]
    [InlineData(" eur ")]
    public void IsSupported_NormalizesBeforeAnswering(string code)
    {
        Assert.True(CurrencyCatalog.IsSupported(code));
    }

    [Theory]
    [InlineData("JPY")]
    [InlineData("KRW")]
    [InlineData("")]
    [InlineData(null)]
    public void IsSupported_RejectsEverythingOutsideTheCatalog(string? code)
    {
        Assert.False(CurrencyCatalog.IsSupported(code));
    }

    [Fact]
    public void Find_UnknownCode_ReturnsNull()
    {
        Assert.Null(CurrencyCatalog.Find("JPY"));
        Assert.NotNull(CurrencyCatalog.Find("vnd"));
    }

    [Fact]
    public void ToMinor_Vnd_LeavesWholeDongUnchanged()
    {
        // Hành vi của dữ liệu VND sẵn có: 350.000 đồng vẫn là 350.000 minor unit.
        Assert.Equal(350_000, CurrencyCatalog.ToMinor(350_000m, "VND"));
        Assert.Equal(1, CurrencyCatalog.ToMinor(1m, "VND"));
    }

    [Fact]
    public void ToMinor_TwoDecimalCurrency_ScalesByOneHundred()
    {
        Assert.Equal(3_500_000, CurrencyCatalog.ToMinor(35_000m, "USD"));
        Assert.Equal(3_050, CurrencyCatalog.ToMinor(30.50m, "USD"));
    }

    [Fact]
    public void ToMinor_RoundsHalfAwayFromZero_MatchingThePreviousVndRule()
    {
        // VND từng làm tròn Math.Round(price, 0, AwayFromZero). Giữ nguyên để sự kiện
        // cũ không dịch một đồng nào.
        Assert.Equal(351, CurrencyCatalog.ToMinor(350.5m, "VND"));
        Assert.Equal(351, CurrencyCatalog.ToMinor(350.6m, "VND"));
        Assert.Equal(1_251, CurrencyCatalog.ToMinor(12.505m, "USD"));
        Assert.Equal(-1_251, CurrencyCatalog.ToMinor(-12.505m, "USD"));
    }

    [Fact]
    public void FromMinor_InvertsToMinor()
    {
        Assert.Equal(35_000m, CurrencyCatalog.FromMinor(3_500_000, "USD"));
        Assert.Equal(350_000m, CurrencyCatalog.FromMinor(350_000, "VND"));
        Assert.Equal(30.5m, CurrencyCatalog.FromMinor(3_050, "USD"));
    }

    [Fact]
    public void ToMinor_UnsupportedCode_ThrowsRatherThanAssumingVnd()
    {
        var ex = Assert.Throws<ArgumentException>(() => CurrencyCatalog.ToMinor(100m, "JPY"));
        Assert.Contains("JPY", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToMinor_OverflowingAmount_Throws()
    {
        // decimal(18,2) × 100 vẫn nằm trong long; đây là ranh giới, không phải ngẫu nhiên.
        Assert.Throws<OverflowException>(() => CurrencyCatalog.ToMinor(decimal.MaxValue / 50m, "USD"));
    }
}
