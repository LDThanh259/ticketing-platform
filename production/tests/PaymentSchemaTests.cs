using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;
using Xunit;

public sealed class PaymentSchemaTests
{
    [Fact]
    public void PaymentMigrations_AreDiscoverableByEf()
    {
        using var db = NewContext();

        var migrations = db.Database.GetMigrations().ToArray();

        Assert.Contains("20260914210000_UniquePaymentExceptions", migrations);
        Assert.Contains("20260915120000_PaymentAttemptConcurrencyAndRefundAudit", migrations);
        Assert.Contains("20260915172205_AddPayPalProviderReferencesAndRefund", migrations);
    }

    [Fact]
    public void PaymentAttempt_HasUniquePendingOrderIndex()
    {
        using var db = NewContext();

        var entity = db.Model.FindEntityType(typeof(PaymentAttempt))!;
        var index = entity.GetIndexes().Single(i => i.GetDatabaseName() == "IX_payment_attempts_OrderId_Pending");

        Assert.True(index.IsUnique);
        Assert.Equal(["OrderId"], index.Properties.Select(p => p.Name).ToArray());
        Assert.Equal("\"Status\" = 'Pending'", index.GetFilter());
    }

    [Fact]
    public void PaymentException_StoresRefundAuditAndIdempotency()
    {
        using var db = NewContext();

        var entity = db.Model.FindEntityType(typeof(PaymentException))!;

        Assert.Equal(255, entity.FindProperty(nameof(PaymentException.IdempotencyKey))!.GetMaxLength());
        Assert.Equal(1000, entity.FindProperty(nameof(PaymentException.Reason))!.GetMaxLength());
        Assert.Contains(entity.GetIndexes(), i =>
            i.IsUnique
            && i.Properties.Select(p => p.Name).SequenceEqual([
                nameof(PaymentException.PaymentAttemptId),
                nameof(PaymentException.Type),
                nameof(PaymentException.IdempotencyKey)
            ]));
        Assert.Equal(100, entity.FindProperty(nameof(PaymentException.ProviderRefundReference))!.GetMaxLength());
    }

    [Fact]
    public void PaymentAttempt_StoresProviderAndCaptureReference()
    {
        using var db = NewContext();
        var entity = db.Model.FindEntityType(typeof(PaymentAttempt))!;

        Assert.Equal(32, entity.FindProperty(nameof(PaymentAttempt.Provider))!.GetMaxLength());
        Assert.Equal(100, entity.FindProperty(nameof(PaymentAttempt.ProviderTransactionReference))!.GetMaxLength());
    }

    [Fact]
    public void VnpayAdapter_CreatesVerifiableSandboxUrlWithMinorAmountInProviderUnits()
    {
        var adapter = NewVnpayAdapter();

        var url = adapter.CreateUrl("TP123", 12500, "VND", Guid.NewGuid(), DateTime.UtcNow.AddMinutes(10));
        var query = QueryHelpers.ParseQuery(new Uri(url).Query)
            .ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.Ordinal);

        Assert.Equal("1250000", query["vnp_Amount"]);
        Assert.StartsWith("https://sandbox.vnpayment.vn/", url);
        Assert.True(adapter.Verify(query));
    }

    // ---------------- Currency support ----------------
    // VNPay chỉ thanh toán VND, và hợp đồng của nó nhân amountMinor × 100. Gửi một
    // loại 2 chữ số qua đây sẽ sai 100 lần, nên adapter phải từ chối TRƯỚC khi dựng URL.

    [Fact]
    public void VnpayAdapter_AcceptsVnd()
    {
        var adapter = NewVnpayAdapter();

        Assert.True(adapter.SupportsCurrency("VND"));
        Assert.True(adapter.SupportsCurrency("vnd"));
        Assert.True(adapter.SupportsCurrency(" VND "));
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")]
    [InlineData("GBP")]
    [InlineData("JPY")]
    [InlineData("")]
    [InlineData(null)]
    public void VnpayAdapter_RejectsEveryNonVndCurrency(string? code)
    {
        Assert.False(NewVnpayAdapter().SupportsCurrency(code!));
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")]
    public void VnpayAdapter_RefusesToBuildAUrlForANonVndOrder(string code)
    {
        // Endpoint đã chặn bằng `currency_not_supported` trước khi gọi adapter; đây là
        // lớp phòng thủ thứ hai để một call site khác không lọt số tiền sai lên VNPay.
        var adapter = NewVnpayAdapter();

        var ex = Assert.Throws<InvalidOperationException>(
            () => adapter.CreateUrl("TP123", 12500, code, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(10)));
        Assert.Contains(code, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static VnpayAdapter NewVnpayAdapter() => new(Options.Create(new VnpayOptions
    {
        TmnCode = "SANDBOX",
        HashSecret = "secret",
        BaseUrl = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html",
        ReturnUrl = "http://localhost:5173/payment/return"
    }));

    private static PaymentDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql("Host=localhost;Database=ticketing_schema_test")
            .Options;
        return new PaymentDbContext(options);
    }
}
