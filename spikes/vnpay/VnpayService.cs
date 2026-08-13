using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace VnpaySpike;

public class VnpayService
{
    private readonly string _tmnCode;
    private readonly string _hashSecret;
    private readonly string _vnpUrl;
    private readonly string _returnUrl;

    public VnpayService(IConfiguration config)
    {
        _tmnCode = config["VnPay:TmnCode"]
            ?? throw new InvalidOperationException("VnPay:TmnCode is required.");
        _hashSecret = config["VnPay:HashSecret"]
            ?? throw new InvalidOperationException("VnPay:HashSecret is required.");
        _vnpUrl = config["VnPay:VnpUrl"] ?? "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
        _returnUrl = config["VnPay:ReturnUrl"] ?? "http://localhost:5000/api/vnpay/return";
    }

    public string CreatePaymentUrl(string orderId, long amountVnd, string ipAddress)
    {
        var vnpay = new VnPayLibrary();
        vnpay.AddRequestData("vnp_Version", "2.1.0");
        vnpay.AddRequestData("vnp_Command", "pay");
        vnpay.AddRequestData("vnp_TmnCode", _tmnCode);
        vnpay.AddRequestData("vnp_Amount", (amountVnd * 100).ToString()); // VNPAY amount is minor unit (*100)
        vnpay.AddRequestData("vnp_CreateDate", DateTime.Now.ToString("yyyyMMddHHmmss"));
        vnpay.AddRequestData("vnp_CurrCode", "VND");
        vnpay.AddRequestData("vnp_IpAddr", ipAddress);
        vnpay.AddRequestData("vnp_Locale", "vn");
        vnpay.AddRequestData("vnp_OrderInfo", $"Thanh toan don hang {orderId}");
        vnpay.AddRequestData("vnp_OrderType", "other");
        vnpay.AddRequestData("vnp_ReturnUrl", _returnUrl);
        vnpay.AddRequestData("vnp_TxnRef", orderId);

        return vnpay.CreateRequestUrl(_vnpUrl, _hashSecret);
    }

    public bool ValidateSignature(IQueryCollection query, out string txnRef, out string responseCode)
    {
        var vnpay = new VnPayLibrary();
        foreach (var (key, value) in query)
        {
            if (!string.IsNullOrEmpty(key) && key.StartsWith("vnp_"))
            {
                vnpay.AddResponseData(key, value.ToString());
            }
        }

        txnRef = vnpay.GetResponseData("vnp_TxnRef");
        responseCode = vnpay.GetResponseData("vnp_ResponseCode");
        var vnpSecureHash = query["vnp_SecureHash"].ToString();

        return vnpay.ValidateSignature(vnpSecureHash, _hashSecret);
    }

    public VnpayIpnResult ProcessIpn(IQueryCollection query, PaymentStateStore orders)
    {
        var isValid = ValidateSignature(query, out var txnRef, out var responseCode);
        if (!isValid)
        {
            return new VnpayIpnResult("97", "Invalid Signature", PaymentDecision.InvalidSignature);
        }

        var providerEventId = query["vnp_TransactionNo"].ToString();
        if (string.IsNullOrWhiteSpace(providerEventId))
        {
            providerEventId = $"{txnRef}:{query["vnp_PayDate"]}";
        }

        if (!orders.TryRegisterProviderEvent(providerEventId))
        {
            return new VnpayIpnResult("00", "Duplicate event ignored", PaymentDecision.DuplicateEvent);
        }

        var order = orders.Find(txnRef);
        if (order is null)
        {
            return new VnpayIpnResult("01", "Order not found", PaymentDecision.UnknownOrder);
        }

        if (!long.TryParse(query["vnp_Amount"].ToString(), out var vnpAmount))
        {
            return new VnpayIpnResult("04", "Invalid amount", PaymentDecision.AmountMismatch);
        }

        if (vnpAmount != order.AmountVnd * 100)
        {
            return new VnpayIpnResult("04", "Amount mismatch", PaymentDecision.AmountMismatch);
        }

        var currency = query["vnp_CurrCode"].ToString();
        if (!string.Equals(currency, "VND", StringComparison.OrdinalIgnoreCase))
        {
            return new VnpayIpnResult("05", "Currency mismatch", PaymentDecision.CurrencyMismatch);
        }

        if (responseCode != "00")
        {
            orders.MarkFailed(txnRef);
            return new VnpayIpnResult("00", "Order failed", PaymentDecision.Failed);
        }

        if (order.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            orders.MarkLateSuccessRefundPending(txnRef);
            return new VnpayIpnResult("00", "Late success refund pending", PaymentDecision.LateSuccessRefundPending);
        }

        orders.MarkPaid(txnRef);
        return new VnpayIpnResult("00", "Confirm Success", PaymentDecision.Paid);
    }
}

public enum PaymentDecision
{
    Paid,
    Failed,
    LateSuccessRefundPending,
    DuplicateEvent,
    InvalidSignature,
    UnknownOrder,
    AmountMismatch,
    CurrencyMismatch
}

public record VnpayIpnResult(string RspCode, string Message, PaymentDecision Decision);

public sealed record PaymentOrder(
    string OrderId,
    long AmountVnd,
    string Currency,
    DateTimeOffset ExpiresAt,
    string Status);

public sealed class PaymentStateStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, PaymentOrder> _orders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _providerEvents = new(StringComparer.Ordinal);

    public PaymentOrder Create(string orderId, long amountVnd, TimeSpan ttl)
    {
        var order = new PaymentOrder(orderId, amountVnd, "VND", DateTimeOffset.UtcNow.Add(ttl), "PENDING_PAYMENT");
        lock (_gate)
        {
            _orders[orderId] = order;
        }

        return order;
    }

    public PaymentOrder? Find(string orderId)
    {
        lock (_gate)
        {
            return _orders.TryGetValue(orderId, out var order) ? order : null;
        }
    }

    public bool TryRegisterProviderEvent(string providerEventId)
    {
        lock (_gate)
        {
            return _providerEvents.Add(providerEventId);
        }
    }

    public void MarkPaid(string orderId) => UpdateStatus(orderId, "PAID");

    public void MarkFailed(string orderId) => UpdateStatus(orderId, "FAILED");

    public void MarkLateSuccessRefundPending(string orderId) =>
        UpdateStatus(orderId, "LATE_SUCCESS_REFUND_PENDING");

    private void UpdateStatus(string orderId, string status)
    {
        lock (_gate)
        {
            if (_orders.TryGetValue(orderId, out var order))
            {
                _orders[orderId] = order with { Status = status };
            }
        }
    }
}

public class VnPayLibrary
{
    private readonly SortedList<string, string> _requestData = new(new VnPayCompare());
    private readonly SortedList<string, string> _responseData = new(new VnPayCompare());

    public void AddRequestData(string key, string value)
    {
        if (!string.IsNullOrEmpty(value)) _requestData.Add(key, value);
    }

    public void AddResponseData(string key, string value)
    {
        if (!string.IsNullOrEmpty(value)) _responseData.Add(key, value);
    }

    public string GetResponseData(string key) =>
        _responseData.TryGetValue(key, out var retValue) ? retValue : string.Empty;

    public string CreateRequestUrl(string baseUrl, string vnpHashSecret)
    {
        var data = new StringBuilder();
        foreach (var (key, value) in _requestData)
        {
            if (!string.IsNullOrEmpty(value))
            {
                data.Append(WebUtility.UrlEncode(key) + "=" + WebUtility.UrlEncode(value) + "&");
            }
        }

        var queryString = data.ToString();
        baseUrl += "?" + queryString;

        var rawData = data.ToString().Remove(data.Length - 1, 1);
        var vnpSecureHash = HmacSHA512(vnpHashSecret, rawData);
        baseUrl += "vnp_SecureHash=" + vnpSecureHash;

        return baseUrl;
    }

    public bool ValidateSignature(string inputHash, string secretKey)
    {
        var rspRaw = GetResponseData();
        var myChecksum = HmacSHA512(secretKey, rspRaw);
        return myChecksum.Equals(inputHash, StringComparison.InvariantCultureIgnoreCase);
    }

    private string GetResponseData()
    {
        var data = new StringBuilder();
        if (_responseData.ContainsKey("vnp_SecureHashType")) _responseData.Remove("vnp_SecureHashType");
        if (_responseData.ContainsKey("vnp_SecureHash")) _responseData.Remove("vnp_SecureHash");

        foreach (var (key, value) in _responseData)
        {
            if (!string.IsNullOrEmpty(value))
            {
                data.Append(WebUtility.UrlEncode(key) + "=" + WebUtility.UrlEncode(value) + "&");
            }
        }

        return data.Length > 0 ? data.ToString().Remove(data.Length - 1, 1) : string.Empty;
    }

    private static string HmacSHA512(string key, string inputData)
    {
        var hash = new StringBuilder();
        var keyBytes = Encoding.UTF8.GetBytes(key);
        var inputBytes = Encoding.UTF8.GetBytes(inputData);
        using var hmac = new HMACSHA512(keyBytes);
        var hashValue = hmac.ComputeHash(inputBytes);
        foreach (var theByte in hashValue)
        {
            hash.Append(theByte.ToString("x2"));
        }
        return hash.ToString();
    }
}

public class VnPayCompare : IComparer<string>
{
    public int Compare(string? x, string? y)
    {
        if (x == y) return 0;
        if (x == null) return -1;
        if (y == null) return 1;
        return string.Compare(x, y, StringComparison.Ordinal);
    }
}
