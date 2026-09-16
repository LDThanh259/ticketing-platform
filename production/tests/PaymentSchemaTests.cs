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
        var adapter = new VnpayAdapter(Options.Create(new VnpayOptions
        {
            TmnCode = "SANDBOX",
            HashSecret = "secret",
            BaseUrl = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html",
            ReturnUrl = "http://localhost:5173/payment/return"
        }));

        var url = adapter.CreateUrl("TP123", 12500, "VND", Guid.NewGuid());
        var query = QueryHelpers.ParseQuery(new Uri(url).Query)
            .ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.Ordinal);

        Assert.Equal("1250000", query["vnp_Amount"]);
        Assert.StartsWith("https://sandbox.vnpayment.vn/", url);
        Assert.True(adapter.Verify(query));
    }

    private static PaymentDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql("Host=localhost;Database=ticketing_schema_test")
            .Options;
        return new PaymentDbContext(options);
    }
}
