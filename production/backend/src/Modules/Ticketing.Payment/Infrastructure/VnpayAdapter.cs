using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Ticketing.Payment.Infrastructure;

public sealed class VnpayOptions
{
    public const string SectionName = "VNPay";
    public string TmnCode { get; set; } = "";
    public string HashSecret { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string PaymentUrl { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
    public string IpnUrl { get; set; } = "";
    public string Version { get; set; } = "2.1.0";
    public string Command { get; set; } = "pay";
}

public sealed class VnpayAdapter(IOptions<VnpayOptions> options)
{
    private readonly VnpayOptions _options = options.Value;
    public string MerchantCode => _options.TmnCode;

    /// <summary>
    /// VNPay chỉ thanh toán bằng VND. Ngoài ra hợp đồng của VNPay yêu cầu
    /// <c>vnp_Amount</c> theo đơn vị ×100 — chỉ đúng khi minor unit là 1 đồng, tức VND.
    /// Một currency 2 chữ số đi qua đây sẽ nhân sai 100 lần, nên phải chặn ở endpoint
    /// TRƯỚC khi tạo attempt chứ không đợi provider từ chối.
    /// </summary>
    public bool SupportsCurrency(string currency) =>
        string.Equals(currency?.Trim(), Ticketing.Core.Money.CurrencyCatalog.Vnd.Code, StringComparison.OrdinalIgnoreCase);

    public string CreateUrl(string reference, long amountMinor, string currency, Guid orderId, DateTime expiresAt)
    {
        if (!SupportsCurrency(currency))
            throw new InvalidOperationException($"VNPay does not support currency {currency}.");

        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            // VNPay contract: vnp_Amount = số tiền ×100 (VND không có phần lẻ, nên đây
            // chính là minor unit của CurrencyCatalog cho VND — xem SupportsCurrency).
            ["vnp_Amount"] = checked(amountMinor * 100).ToString(CultureInfo.InvariantCulture),
            ["vnp_Command"] = _options.Command,
            ["vnp_CreateDate"] = ToVnTime(DateTime.UtcNow),
            ["vnp_ExpireDate"] = ToVnTime(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc)),
            ["vnp_CurrCode"] = currency, ["vnp_IpAddr"] = "0.0.0.0", ["vnp_Locale"] = "vn",
            ["vnp_OrderInfo"] = $"Payment {orderId}", ["vnp_OrderType"] = "other",
            ["vnp_ReturnUrl"] = _options.ReturnUrl, ["vnp_TmnCode"] = _options.TmnCode,
            ["vnp_TxnRef"] = reference, ["vnp_Version"] = _options.Version
        };
        var query = BuildQuery(fields);
        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl) ? _options.PaymentUrl : _options.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("VNPay:BaseUrl is required.");
        return $"{baseUrl}?{query}&vnp_SecureHash={Sign(query)}";
    }

    public bool Verify(IReadOnlyDictionary<string, string> values)
    {
        if (!values.TryGetValue("vnp_SecureHash", out var supplied)) return false;
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in values.Where(p => p.Key.StartsWith("vnp_", StringComparison.Ordinal)
                     && p.Key is not "vnp_SecureHash" and not "vnp_SecureHashType"))
            fields[pair.Key] = pair.Value;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(BuildQuery(fields))),
            Encoding.UTF8.GetBytes(supplied));
    }

    private string Sign(string data)
    {
        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(_options.HashSecret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(data))).ToLowerInvariant();
    }

    private static string ToVnTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"))
            .ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    private static string BuildQuery(IEnumerable<KeyValuePair<string, string>> fields) =>
        string.Join("&", fields.Select(p => $"{WebUtility.UrlEncode(p.Key)}={WebUtility.UrlEncode(p.Value)}"));
}
