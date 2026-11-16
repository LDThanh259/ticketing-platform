using System.Net;
using Microsoft.Extensions.Options;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Infrastructure;
using Xunit;

public sealed class PayPalAdapterTests
{
    [Fact]
    public async Task QueryPayment_ReadsCaptureMoneyNotRequestedOrderMoney()
    {
        var (adapter, handler) = Adapter(Order("COMPLETED", "12.34"));
        var result = await adapter.QueryPaymentAsync("ORDER", default);
        Assert.Equal(PaymentProviderStatus.Succeeded, result.Status);
        Assert.Equal("ORDER", result.ProviderReference);
        Assert.Equal("CAPTURE", result.TransactionReference);
        Assert.Null(result.RefundReference);
        Assert.Equal(1234L, result.AmountMinor);
        Assert.Equal("USD", result.Currency);
        Assert.Equal("/v2/checkout/orders/ORDER", handler.LastPath);
    }

    [Theory]
    [InlineData("PENDING", PaymentProviderStatus.Pending)]
    [InlineData("DECLINED", PaymentProviderStatus.Failed)]
    [InlineData("UNRECOGNIZED", PaymentProviderStatus.Unknown)]
    public async Task QueryPayment_OrderCompletedDoesNotImplyCaptureSuccess(string status, PaymentProviderStatus expected)
    {
        var (adapter, _) = Adapter(Order(status, "12.34"));
        Assert.Equal(expected, (await adapter.QueryPaymentAsync("ORDER", default)).Status);
    }

    [Fact]
    public async Task QueryPayment_NoCaptureCannotConfirmPayment()
    {
        var (adapter, _) = Adapter("""{"id":"ORDER","status":"COMPLETED","purchase_units":[{"amount":{"value":"12.34","currency_code":"USD"}}]}""");
        var result = await adapter.QueryPaymentAsync("ORDER", default);
        Assert.Equal(PaymentProviderStatus.Pending, result.Status);
        Assert.Null(result.AmountMinor);
        Assert.Null(result.TransactionReference);
    }

    [Theory]
    [InlineData("12.345")]
    [InlineData("garbage")]
    [InlineData("-1.00")]
    [InlineData("0")]
    [InlineData("1,000.00")]
    [InlineData("9999999999999999999999999999")]
    public async Task QueryPayment_RejectsInvalidOrRoundedMoney(string amount)
    {
        var (adapter, _) = Adapter(Order("COMPLETED", amount));
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.QueryPaymentAsync("ORDER", default));
    }

    [Fact]
    public async Task QueryPayment_RejectsResponseForAnotherReference()
    {
        var (adapter, _) = Adapter(Order("COMPLETED", "12.34"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.QueryPaymentAsync("OTHER", default));
    }

    // ---------------- Currency support ----------------
    // Adapter format/parse luôn *100, nên chỉ loại 2 chữ số mới đi qua được. Danh sách
    // cũ liệt kê tay và có JPY/KRW (0 chữ số) — những mã đó sẽ bị gửi sai 100 lần.

    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")]
    [InlineData("GBP")]
    public void SupportsCurrency_AcceptsTwoDecimalCurrencies(string code)
    {
        var (adapter, _) = Adapter(Order("COMPLETED", "12.34"));
        Assert.True(adapter.SupportsCurrency(code));
    }

    [Theory]
    [InlineData("VND")]   // PayPal không hỗ trợ; VNPay mới là cổng của VND
    [InlineData("JPY")]   // 0 chữ số → adapter chia 100 sẽ sai
    [InlineData("KRW")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void SupportsCurrency_RejectsEverythingTheAdapterWouldMisformat(string? code)
    {
        var (adapter, _) = Adapter(Order("COMPLETED", "12.34"));
        Assert.False(adapter.SupportsCurrency(code!));
    }

    [Fact]
    public void SupportsCurrency_IgnoresCaseAndPadding()
    {
        var (adapter, _) = Adapter(Order("COMPLETED", "12.34"));
        Assert.True(adapter.SupportsCurrency("usd"));
        Assert.True(adapter.SupportsCurrency(" USD "));
    }

    [Fact]
    public async Task CreateCheckout_SendsMinorUnitsAsCentsForATwoDecimalCurrency()
    {
        var (adapter, handler) = Adapter(CheckoutCreated());
        var result = await adapter.CreateCheckoutAsync(
            new PaymentProviderCreateRequest(
                Guid.NewGuid(), Guid.NewGuid(), "ORDER-REF", 1234L, "USD",
                "https://back/return", "https://back/webhook"), default);

        Assert.Equal("PROVIDER-ORDER", result.ProviderReference);
        // 1234 cent phải ra đúng "12.34" — nếu không là mất 100 lần tiền.
        Assert.Contains("\"value\":\"12.34\"", handler.LastBody);
        Assert.Contains("\"currency_code\":\"USD\"", handler.LastBody);
    }

    [Fact]
    public async Task CreateCheckout_UsesTheRequestCurrencyWithoutSubstitutingAnother()
    {
        var (adapter, handler) = Adapter(CheckoutCreated());
        await adapter.CreateCheckoutAsync(
            new PaymentProviderCreateRequest(
                Guid.NewGuid(), Guid.NewGuid(), "ORDER-REF", 1234L, "EUR",
                "https://back/return", "https://back/webhook"), default);

        Assert.Contains("\"currency_code\":\"EUR\"", handler.LastBody);
        Assert.DoesNotContain("USD", handler.LastBody);
    }

    [Fact]
    public async Task RestRequests_ReuseTheOAuthTokenUntilItExpires()
    {
        var (adapter, handler) = Adapter(Order("COMPLETED", "12.34"));
        await adapter.QueryPaymentAsync("ORDER", default);
        await adapter.QueryPaymentAsync("ORDER", default);

        Assert.Equal(1, handler.TokenCalls);
    }

    [Fact]
    public async Task RestRequests_ConcurrentTokenRefreshIsSingleFlight()
    {
        var (adapter, handler) = Adapter(Order("COMPLETED", "12.34"));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => adapter.QueryPaymentAsync("ORDER", default)));

        Assert.Equal(1, handler.TokenCalls);
    }

    private static string CheckoutCreated() => """
        {"id":"PROVIDER-ORDER","status":"CREATED",
         "links":[{"rel":"approve","href":"https://paypal.test/approve/PROVIDER-ORDER"}]}
        """;

    [Fact]
    public async Task QueryPayment_RejectsMultiplePurchaseUnits()
    {
        var (adapter, _) = Adapter("""{"id":"ORDER","purchase_units":[{},{}]}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.QueryPaymentAsync("ORDER", default));
    }

    [Fact]
    public async Task QueryPayment_RejectsMultipleCaptures()
    {
        var (adapter, _) = Adapter("""{"id":"ORDER","purchase_units":[{"payments":{"captures":[{},{}]}}]}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.QueryPaymentAsync("ORDER", default));
    }

    [Fact]
    public async Task QueryRefund_ReadsActualReferenceAndMoney()
    {
        var (adapter, handler) = Adapter("""{"id":"REFUND","status":"COMPLETED","amount":{"value":"12.34","currency_code":"USD"}}""");
        var result = await adapter.QueryRefundAsync("REFUND", default);
        Assert.Equal(PaymentProviderStatus.Succeeded, result.Status);
        Assert.Equal("REFUND", result.ProviderReference);
        Assert.Equal("REFUND", result.RefundReference);
        Assert.Equal(1234L, result.AmountMinor);
        Assert.Equal("USD", result.Currency);
        Assert.Equal("/v2/payments/refunds/REFUND", handler.LastPath);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Query_TransientFailureIsNotSuccess(HttpStatusCode code)
    {
        var (adapter, _) = Adapter("{}", code);
        await Assert.ThrowsAsync<HttpRequestException>(() => adapter.QueryPaymentAsync("ORDER", default));
    }

    [Fact]
    public async Task Webhook_FailedSignatureReturnsNoVerifiedEvent()
    {
        var (adapter, _) = Adapter("""{"verification_status":"FAILURE"}""");
        var result = await adapter.VerifyWebhookAsync(new PaymentProviderWebhookRequest(Headers(), """
            {"id":"EVENT","event_type":"PAYMENT.CAPTURE.COMPLETED","resource":{"id":"CAPTURE"}}
            """), default);
        Assert.Null(result);
    }

    [Fact]
    public async Task Webhook_RejectsUntrustedCertificateUrlBeforeRemoteVerification()
    {
        var handler = new StubHttp("{}", HttpStatusCode.OK);
        var adapter = new PayPalAdapter(handler, Options.Create(new PayPalOptions
        {
            ClientId = "test-only", ClientSecret = "test-only", WebhookId = "test-only"
        }));
        var headers = Headers();
        headers["PAYPAL-CERT-URL"] = "https://paypal.com.attacker.invalid/v1/notifications/certs/CERT";

        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.VerifyWebhookAsync(
            new PaymentProviderWebhookRequest(headers, "{}"), default));

        Assert.Null(handler.LastPath);
        Assert.Equal(0, handler.TokenCalls);
    }

    [Fact]
    public async Task Webhook_RejectsStaleTransmissionBeforeRemoteVerification()
    {
        var (adapter, handler) = Adapter("{}");
        var headers = Headers();
        headers["PAYPAL-TRANSMISSION-TIME"] = DateTimeOffset.UtcNow.AddMinutes(-6).ToString("O");

        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.VerifyWebhookAsync(
            new PaymentProviderWebhookRequest(headers, "{}"), default));

        Assert.Null(handler.LastPath);
        Assert.Equal(0, handler.TokenCalls);
    }

    [Fact]
    public async Task Webhook_RejectsMissingEventIdInsteadOfUsingTransmissionId()
    {
        var (adapter, handler) = Adapter("""{"verification_status":"SUCCESS"}""");

        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.VerifyWebhookAsync(
            new PaymentProviderWebhookRequest(Headers(), """
                {"event_type":"PAYMENT.CAPTURE.COMPLETED","resource":{"id":"CAPTURE"}}
                """), default));

        Assert.Null(handler.LastPath);
    }

    [Fact]
    public async Task Webhook_MissingWebhookIdFailsBeforeRemoteVerification()
    {
        var handler = new StubHttp("""{"verification_status":"SUCCESS"}""", HttpStatusCode.OK);
        var adapter = new PayPalAdapter(handler, Options.Create(new PayPalOptions
        {
            ClientId = "test-only", ClientSecret = "test-only", WebhookId = " "
        }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.VerifyWebhookAsync(
            new PaymentProviderWebhookRequest(Headers(), "{}"), default));

        Assert.Null(handler.LastPath);
    }

    [Fact]
    public async Task Webhook_VerifiedCaptureCarriesMoneyAndReferences()
    {
        var (adapter, _) = Adapter("""{"verification_status":"SUCCESS"}""");
        var result = await adapter.VerifyWebhookAsync(new PaymentProviderWebhookRequest(Headers(), """
            {"id":"EVENT","event_type":"PAYMENT.CAPTURE.COMPLETED","resource":{
                "id":"CAPTURE","amount":{"value":"12.34","currency_code":"USD"},
                "supplementary_data":{"related_ids":{"order_id":"ORDER"}}}}
            """), default);
        Assert.NotNull(result);
        Assert.Equal("ORDER", result.ProviderReference);
        Assert.Equal("CAPTURE", result.TransactionReference);
        Assert.Equal(1234, result.AmountMinor);
        Assert.Equal("USD", result.Currency);
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", result.EventType);
    }

    [Fact]
    public async Task Webhook_ApprovedCheckoutCarriesOrderReferenceForServerCapture()
    {
        var (adapter, _) = Adapter("""{"verification_status":"SUCCESS"}""");
        var result = await adapter.VerifyWebhookAsync(new PaymentProviderWebhookRequest(Headers(), """
            {"id":"APPROVAL-EVENT","event_type":"CHECKOUT.ORDER.APPROVED","resource":{
                "id":"ORDER","purchase_units":[{"amount":{"value":"12.34","currency_code":"USD"}}]}}
            """), default);

        Assert.NotNull(result);
        Assert.Equal("CHECKOUT.ORDER.APPROVED", result.EventType);
        Assert.Equal("ORDER", result.ProviderReference);
        Assert.Null(result.TransactionReference);
        Assert.Equal(1234, result.AmountMinor);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public async Task CreateRefund_PreservesDurableRequestKeyAndVerifiesMoney()
    {
        var (adapter, handler) = Adapter("""{"id":"REFUND","status":"COMPLETED","amount":{"value":"12.34","currency_code":"USD"}}""");
        var result = await adapter.CreateRefundAsync(new("CAPTURE", 1234, "USD", "durable-refund-key", "Test"), default);
        Assert.Equal("durable-refund-key", handler.RequestId);
        Assert.Equal("/v2/payments/captures/CAPTURE/refund", handler.LastPath);
        Assert.Contains("\"value\":\"12.34\"", handler.LastBody);
        Assert.Contains("\"currency_code\":\"USD\"", handler.LastBody);
        Assert.Equal(1234L, result.AmountMinor);
        Assert.Equal("USD", result.Currency);
        Assert.Equal(PaymentProviderStatus.Succeeded, result.Status);
    }

    private static string Order(string status, string amount) =>
        "{\"id\":\"ORDER\",\"status\":\"COMPLETED\",\"purchase_units\":[{" +
        "\"amount\":{\"value\":\"999.00\",\"currency_code\":\"EUR\"}," +
        "\"payments\":{\"captures\":[{\"id\":\"CAPTURE\",\"status\":\"" + status + "\"," +
        "\"amount\":{\"value\":\"" + amount + "\",\"currency_code\":\"USD\"}}]}}]}";

    private static Dictionary<string, string> Headers() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["PAYPAL-AUTH-ALGO"] = "SHA256withRSA", ["PAYPAL-CERT-URL"] = "https://api-m.sandbox.paypal.com/v1/notifications/certs/CERT-123",
        ["PAYPAL-TRANSMISSION-ID"] = "transmission-test", ["PAYPAL-TRANSMISSION-SIG"] = "test",
        ["PAYPAL-TRANSMISSION-TIME"] = DateTimeOffset.UtcNow.ToString("O")
    };

    private static (PayPalAdapter, StubHttp) Adapter(string json, HttpStatusCode code = HttpStatusCode.OK)
    {
        var handler = new StubHttp(json, code);
        return (new PayPalAdapter(handler, Options.Create(new PayPalOptions
        {
            ClientId = "test-only", ClientSecret = "test-only", WebhookId = "test-only"
        })), handler);
    }

    private sealed class StubHttp(string json, HttpStatusCode code) : HttpMessageHandler, IHttpClientFactory
    {
        public string? LastPath { get; private set; }
        public int TokenCalls { get; private set; }
        public string? RequestId { get; private set; }
        /// <summary>Body JSON của request gần nhất — cần để assert số tiền đã format.</summary>
        public string? LastBody { get; private set; }
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("https://example.invalid") };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/oauth2/token")
            {
                TokenCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"access_token\":\"test-token\",\"expires_in\":3600}")
                };
            }
            LastPath = request.RequestUri.AbsolutePath;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            RequestId = request.Headers.TryGetValues("PayPal-Request-Id", out var values) ? values.Single() : null;
            return new HttpResponseMessage(code) { Content = new StringContent(json) };
        }
    }
}
