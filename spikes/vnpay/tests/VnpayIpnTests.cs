using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using VnpaySpike;
using Xunit;

namespace VnpaySpike.Tests;

public sealed class VnpayIpnTests
{
    private const string Secret = "TEST_HASH_SECRET";

    [Fact]
    public void ProcessIpn_ValidSuccess_MarksOrderPaid()
    {
        var service = CreateService();
        var store = new PaymentStateStore();
        store.Create("order-1", 100_000, TimeSpan.FromMinutes(15));

        var result = service.ProcessIpn(CreateSignedQuery("order-1", 100_000, "VND", "00", "event-1"), store);

        Assert.Equal(PaymentDecision.Paid, result.Decision);
        Assert.Equal("PAID", store.Find("order-1")?.Status);
    }

    [Fact]
    public void ProcessIpn_DuplicateEvent_IsIdempotent()
    {
        var service = CreateService();
        var store = new PaymentStateStore();
        store.Create("order-1", 100_000, TimeSpan.FromMinutes(15));
        var query = CreateSignedQuery("order-1", 100_000, "VND", "00", "event-1");

        service.ProcessIpn(query, store);
        var second = service.ProcessIpn(query, store);

        Assert.Equal(PaymentDecision.DuplicateEvent, second.Decision);
        Assert.Equal("PAID", store.Find("order-1")?.Status);
    }

    [Fact]
    public void ProcessIpn_ExpiredOrderSuccess_MarksLateSuccessRefundPending()
    {
        var service = CreateService();
        var store = new PaymentStateStore();
        store.Create("order-1", 100_000, TimeSpan.FromSeconds(-1));

        var result = service.ProcessIpn(CreateSignedQuery("order-1", 100_000, "VND", "00", "event-1"), store);

        Assert.Equal(PaymentDecision.LateSuccessRefundPending, result.Decision);
        Assert.Equal("LATE_SUCCESS_REFUND_PENDING", store.Find("order-1")?.Status);
    }

    [Fact]
    public void ProcessIpn_UnknownOrder_IsRejected()
    {
        var service = CreateService();
        var store = new PaymentStateStore();

        var result = service.ProcessIpn(CreateSignedQuery("missing", 100_000, "VND", "00", "event-1"), store);

        Assert.Equal(PaymentDecision.UnknownOrder, result.Decision);
    }

    [Theory]
    [InlineData(101_000, "VND", PaymentDecision.AmountMismatch)]
    [InlineData(100_000, "USD", PaymentDecision.CurrencyMismatch)]
    public void ProcessIpn_MismatchedSettlementFields_AreRejected(
        long amountVnd,
        string currency,
        PaymentDecision expected)
    {
        var service = CreateService();
        var store = new PaymentStateStore();
        store.Create("order-1", 100_000, TimeSpan.FromMinutes(15));

        var result = service.ProcessIpn(CreateSignedQuery("order-1", amountVnd, currency, "00", "event-1"), store);

        Assert.Equal(expected, result.Decision);
    }

    private static VnpayService CreateService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["VnPay:TmnCode"] = "TEST_TMN",
                ["VnPay:HashSecret"] = Secret
            })
            .Build();

        return new VnpayService(config);
    }

    private static QueryCollection CreateSignedQuery(
        string orderId,
        long amountVnd,
        string currency,
        string responseCode,
        string eventId)
    {
        var values = new SortedList<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Amount"] = (amountVnd * 100).ToString(),
            ["vnp_CurrCode"] = currency,
            ["vnp_ResponseCode"] = responseCode,
            ["vnp_TmnCode"] = "TEST_TMN",
            ["vnp_TransactionNo"] = eventId,
            ["vnp_TxnRef"] = orderId
        };

        var rawData = string.Join("&", values.Select(pair =>
            $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        var hash = HmacSha512(Secret, rawData);

        var query = values.ToDictionary(
            pair => pair.Key,
            pair => new StringValues(pair.Value),
            StringComparer.Ordinal);
        query["vnp_SecureHash"] = new StringValues(hash);

        return new QueryCollection(query);
    }

    private static string HmacSha512(string key, string input)
    {
        using var hmac = new System.Security.Cryptography.HMACSHA512(System.Text.Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }
}
