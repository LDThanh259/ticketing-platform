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
        _tmnCode = config["VnPay:TmnCode"] ?? "DEMO_TMNCODE";
        _hashSecret = config["VnPay:HashSecret"] ?? "DEMO_HASHSECRET_8080808080808080";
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
