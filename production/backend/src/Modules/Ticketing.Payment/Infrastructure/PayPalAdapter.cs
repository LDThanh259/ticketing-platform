using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Ticketing.Core.Money;
using Ticketing.Payment.Contracts;

namespace Ticketing.Payment.Infrastructure;

public sealed class PayPalOptions
{
    public const string SectionName = "PayPal";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api-m.sandbox.paypal.com";
    public string WebhookId { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
    public string CancelUrl { get; set; } = "";
}

public sealed class PayPalAdapter(
    IHttpClientFactory clients,
    IOptions<PayPalOptions> options) : IPaymentProvider
{
    private readonly PayPalOptions _options = options.Value;
    private readonly SemaphoreSlim _tokenGate = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpiresAt;
    public string ProviderName => "PayPal";

    /// <summary>
    /// PayPal KHÔNG hỗ trợ VND. Cổng cho VND là VNPay.
    ///
    /// Xác minh 2026-09-27 trên sandbox: `POST /v2/checkout/orders` với
    /// `currency_code: "VND"` trả `422 UNPROCESSABLE_ENTITY` /
    /// `CURRENCY_NOT_SUPPORTED`. Ngoài ra VND là tiền tệ 0 chữ số thập phân nên
    /// <see cref="FormatAmount"/> (luôn 2 chữ số) vốn đã sai định dạng cho VND.
    ///
    /// <para>Danh sách lấy TỪ <see cref="CurrencyCatalog"/> chứ không liệt kê tay, để
    /// danh sách của sự kiện và danh sách của cổng không trôi khỏi nhau. Chỉ những
    /// loại <b>2 chữ số thập phân</b> mới đi qua adapter này được: <see cref="FormatAmount"/>
    /// luôn chia 100 và <see cref="ParseAmount"/> luôn nhân 100, nên một loại 0 chữ số
    /// (JPY, KRW) sẽ bị gửi sai số tiền — adapter trước đây liệt kê chúng và đó là
    /// lỗi, không phải hỗ trợ thật.</para>
    ///
    /// <para>Danh sách đầy đủ của PayPal:
    /// https://developer.paypal.com/docs/integration/direct/rest/currency-codes/ —
    /// thêm loại khác phải kiểm lại số chữ số thập phân của nó VÀ thêm nó vào
    /// <see cref="CurrencyCatalog"/> cùng lúc.</para>
    /// </summary>
    private static readonly HashSet<string> Supported = CurrencyCatalog.Supported
        .Where(c => c.MinorUnitDigits == 2)
        .Select(c => c.Code)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool SupportsCurrency(string currency) =>
        !string.IsNullOrWhiteSpace(currency) && Supported.Contains(currency.Trim());

    public async Task<PaymentProviderCheckoutResult> CreateCheckoutAsync(
        PaymentProviderCreateRequest request, CancellationToken ct)
    {
        var body = new
        {
            intent = "CAPTURE",
            purchase_units = new[]
            {
                new
                {
                    reference_id = request.AttemptId.ToString("N"),
                    custom_id = request.AttemptId.ToString("N"),
                    amount = new { currency_code = request.Currency, value = FormatAmount(request.AmountMinor) }
                }
            },
            application_context = new
            {
                return_url = string.IsNullOrWhiteSpace(request.ReturnUrl) ? RequiredOption(_options.ReturnUrl, "PayPal:ReturnUrl") : request.ReturnUrl,
                cancel_url = _options.CancelUrl
            }
        };
        using var response = await SendAsync(HttpMethod.Post, "/v2/checkout/orders", body,
            request.IdempotencyKey ?? request.ProviderReference, ct);
        using var json = await ParseAsync(response, ct);
        var providerReference = Required(json.RootElement, "id");
        var redirect = json.RootElement.GetProperty("links").EnumerateArray()
            .FirstOrDefault(x => x.GetProperty("rel").GetString() == "approve")
            .GetProperty("href").GetString();
        if (string.IsNullOrWhiteSpace(redirect)) throw new InvalidOperationException("PayPal approval link missing.");
        return new PaymentProviderCheckoutResult(redirect, providerReference, json.RootElement.GetRawText());
    }

    public async Task<PaymentProviderCaptureResult> CapturePaymentAsync(string providerReference, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post,
            $"/v2/checkout/orders/{Uri.EscapeDataString(providerReference)}/capture",
            new { }, $"capture:{providerReference}", ct);
        using var json = await ParseAsync(response, ct);
        var status = string.Equals(FindString(json.RootElement, "status"), "COMPLETED", StringComparison.OrdinalIgnoreCase)
            ? PaymentProviderStatus.Succeeded : PaymentProviderStatus.Pending;
        var captureId = FindString(json.RootElement, "purchase_units", "0", "payments", "captures", "0", "id");
        return new PaymentProviderCaptureResult(captureId, status, json.RootElement.GetRawText());
    }

    public async Task<PaymentProviderWebhookResult?> VerifyWebhookAsync(
        PaymentProviderWebhookRequest request, CancellationToken ct)
    {
        _ = RequiredOption(_options.WebhookId, "PayPal:WebhookId");
        ValidateWebhookHeaders(request.Headers);
        using var eventJson = JsonDocument.Parse(request.RawBody);
        if (eventJson.RootElement.ValueKind != JsonValueKind.Object
            || string.IsNullOrWhiteSpace(FindString(eventJson.RootElement, "id"))
            || string.IsNullOrWhiteSpace(FindString(eventJson.RootElement, "event_type"))
            || !eventJson.RootElement.TryGetProperty("resource", out var resource)
            || resource.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("PayPal webhook event envelope is invalid.");

        var headers = request.Headers;
        var verifyBody = new
        {
            auth_algo = Header(headers, "PAYPAL-AUTH-ALGO"),
            cert_url = Header(headers, "PAYPAL-CERT-URL"),
            transmission_id = Header(headers, "PAYPAL-TRANSMISSION-ID"),
            transmission_sig = Header(headers, "PAYPAL-TRANSMISSION-SIG"),
            transmission_time = Header(headers, "PAYPAL-TRANSMISSION-TIME"),
            webhook_id = RequiredOption(_options.WebhookId, "PayPal:WebhookId"),
            webhook_event = eventJson.RootElement
        };
        using var response = await SendAsync(HttpMethod.Post, "/v1/notifications/verify-webhook-signature", verifyBody, null, ct);
        using var verified = await ParseAsync(response, ct);
        if (!string.Equals(verified.RootElement.GetProperty("verification_status").GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
            return null;

        var eventType = eventJson.RootElement.GetProperty("event_type").GetString() ?? "";
        var reference = eventType == "CHECKOUT.ORDER.APPROVED"
            ? FindString(resource, "id")
            : FindString(resource, "supplementary_data", "related_ids", "order_id")
                ?? FindString(resource, "disputed_transactions", "0", "seller_transaction_id")
                ?? FindString(resource, "custom_id");
        var transaction = eventType == "CHECKOUT.ORDER.APPROVED"
            ? null
            : FindString(resource, "id")
                ?? FindString(resource, "disputed_transactions", "0", "seller_transaction_id");
        var amountValue = FindString(resource, "amount", "value")
            ?? FindString(resource, "purchase_units", "0", "amount", "value")
            ?? FindString(resource, "disputed_transactions", "0", "gross_amount", "value");
        var currency = FindString(resource, "amount", "currency_code")
            ?? FindString(resource, "purchase_units", "0", "amount", "currency_code")
            ?? FindString(resource, "disputed_transactions", "0", "gross_amount", "currency_code");
        long? amount = string.IsNullOrWhiteSpace(amountValue) ? null : ParseAmount(amountValue);
        var status = eventType switch
        {
            "PAYMENT.CAPTURE.COMPLETED" => PaymentProviderStatus.Succeeded,
            "PAYMENT.CAPTURE.DENIED" or "PAYMENT.CAPTURE.REVERSED"
                or "PAYMENT.CAPTURE.REFUNDED" or "CHECKOUT.PAYMENT-APPROVAL.REVERSED" => PaymentProviderStatus.Failed,
            _ => PaymentProviderStatus.Pending
        };
        return new PaymentProviderWebhookResult(
            Required(eventJson.RootElement, "id"), reference ?? "", transaction, status,
            amount, currency, eventJson.RootElement.GetRawText(), eventType);
    }

    public async Task<PaymentProviderRefundResult> CreateRefundAsync(PaymentProviderRefundRequest request, CancellationToken ct)
    {
        var body = new
        {
            amount = new { value = FormatAmount(request.AmountMinor), currency_code = request.Currency },
            note_to_payer = request.Reason
        };
        using var response = await SendAsync(HttpMethod.Post,
            $"/v2/payments/captures/{Uri.EscapeDataString(request.ProviderCaptureReference)}/refund",
            body, request.IdempotencyKey, ct);
        using var json = await ParseAsync(response, ct);
        var root = json.RootElement;
        var status = ParseStatus(FindString(root, "status"));
        return new PaymentProviderRefundResult(Required(root, "id"), status, "{}",
            ParseAmount(FindString(root, "amount", "value")),
            FindString(root, "amount", "currency_code"));
    }

    public Task<PaymentProviderQueryResult> QueryPaymentAsync(string providerReference, CancellationToken ct) =>
        QueryAsync($"/v2/checkout/orders/{Uri.EscapeDataString(providerReference)}", providerReference, ct);

    public Task<PaymentProviderQueryResult> QueryRefundAsync(string providerRefundReference, CancellationToken ct) =>
        QueryAsync($"/v2/payments/refunds/{Uri.EscapeDataString(providerRefundReference)}", providerRefundReference, ct);

    private async Task<PaymentProviderQueryResult> QueryAsync(string path, string reference, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, null, ct);
        using var json = await ParseAsync(response, ct);
        var root = json.RootElement;
        var actualReference = Required(root, "id");
        if (!string.Equals(actualReference, reference, StringComparison.Ordinal))
            throw new InvalidOperationException("PayPal query reference mismatch.");
        if (path.Contains("/refunds/", StringComparison.Ordinal))
            return new PaymentProviderQueryResult(actualReference, ParseStatus(FindString(root, "status")),
                null, actualReference, "{}", ParseAmount(FindString(root, "amount", "value")),
                FindString(root, "amount", "currency_code"));

        // This checkout creates exactly one purchase unit/capture. Never infer capture
        // success from the order status or fall back to the requested order amount.
        if (!root.TryGetProperty("purchase_units", out var units)
            || units.ValueKind != JsonValueKind.Array || units.GetArrayLength() != 1)
            throw new InvalidOperationException("PayPal query has ambiguous purchase units.");
        var unit = units[0];
        if (!unit.TryGetProperty("payments", out var payments)
            || !payments.TryGetProperty("captures", out var captures)
            || captures.ValueKind != JsonValueKind.Array || captures.GetArrayLength() == 0)
            return new PaymentProviderQueryResult(actualReference, PaymentProviderStatus.Pending, null, null, "{}");
        if (captures.GetArrayLength() != 1)
            throw new InvalidOperationException("PayPal query has ambiguous captures.");
        var capture = captures[0];
        return new PaymentProviderQueryResult(actualReference, ParseStatus(FindString(capture, "status")),
            Required(capture, "id"), null, "{}", ParseAmount(FindString(capture, "amount", "value")),
            FindString(capture, "amount", "currency_code"));
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, string? requestId, CancellationToken ct)
    {
        var client = clients.CreateClient("PayPal");
        var token = await GetAccessTokenAsync(client, ct);

        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("PayPal-Request-Id", requestId);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private async Task<string> GetAccessTokenAsync(HttpClient client, CancellationToken ct)
    {
        if (_accessToken is not null && _accessTokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
            return _accessToken;

        await _tokenGate.WaitAsync(ct);
        try
        {
            if (_accessToken is not null && _accessTokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
                return _accessToken;

        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/oauth2/token");
        tokenRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{RequiredOption(_options.ClientId, "PayPal:ClientId")}:{RequiredOption(_options.ClientSecret, "PayPal:ClientSecret")}")));
            tokenRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        tokenRequest.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" });
            using var tokenResponse = await client.SendAsync(tokenRequest, HttpCompletionOption.ResponseHeadersRead, ct);
        using var tokenJson = await ParseAsync(tokenResponse, ct);
        var token = Required(tokenJson.RootElement, "access_token");
            if (!tokenJson.RootElement.TryGetProperty("expires_in", out var expiresElement)
                || !expiresElement.TryGetInt32(out var expiresIn) || expiresIn <= 60)
                throw new InvalidOperationException("PayPal token response has no usable expiry.");

            _accessToken = token;
            _accessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
            return token;
        }
        finally
        {
            _tokenGate.Release();
        }
    }

    private static void ValidateWebhookHeaders(IReadOnlyDictionary<string, string> headers)
    {
        var certUrl = Header(headers, "PAYPAL-CERT-URL");
        if (!Uri.TryCreate(certUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !(uri.Host.Equals("paypal.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".paypal.com", StringComparison.OrdinalIgnoreCase))
            || !uri.AbsolutePath.StartsWith("/v1/notifications/certs/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("PayPal certificate URL is not trusted.");

        _ = Header(headers, "PAYPAL-AUTH-ALGO");
        _ = Header(headers, "PAYPAL-TRANSMISSION-ID");
        _ = Header(headers, "PAYPAL-TRANSMISSION-SIG");
        var transmissionTime = Header(headers, "PAYPAL-TRANSMISSION-TIME");
        if (!DateTimeOffset.TryParse(transmissionTime, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var sentAt)
            || (DateTimeOffset.UtcNow - sentAt).Duration() > TimeSpan.FromMinutes(5))
            throw new InvalidOperationException("PayPal webhook transmission time is outside the allowed window.");
    }

    private static async Task<JsonDocument> ParseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"PayPal returned {(int)response.StatusCode}.");
        return JsonDocument.Parse(body);
    }

    private static string FormatAmount(long amountMinor) => (amountMinor / 100m).ToString("0.00", CultureInfo.InvariantCulture);
    private static long ParseAmount(string? value)
    {
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0 || amount > long.MaxValue / 100m || decimal.Truncate(amount * 100m) != amount * 100m)
            throw new InvalidOperationException("PayPal amount must be positive, exact minor units.");
        return (long)(amount * 100m);
    }

    private static PaymentProviderStatus ParseStatus(string? status) => status switch
    {
        "COMPLETED" => PaymentProviderStatus.Succeeded,
        "PENDING" or "CREATED" or "APPROVED" => PaymentProviderStatus.Pending,
        "FAILED" or "CANCELLED" or "VOIDED" or "DENIED" or "DECLINED" or "REFUNDED" => PaymentProviderStatus.Failed,
        _ => PaymentProviderStatus.Unknown
    };
    private static string Required(JsonElement element, string property) => FindString(element, property) ?? throw new InvalidOperationException($"PayPal response missing {property}.");
    private static string RequiredOption(string value, string name) => string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException($"{name} is required.") : value;
    private static string Header(IReadOnlyDictionary<string, string> headers, string name) => headers.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value ?? throw new InvalidOperationException($"PayPal header {name} is required.");
    private static string? FindString(JsonElement element, params string[] path)
    {
        foreach (var part in path)
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(part, out var property)) element = property;
            else if (element.ValueKind == JsonValueKind.Array && int.TryParse(part, out var index) && index < element.GetArrayLength()) element = element[index];
            else return null;
        }
        return element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    }
}
