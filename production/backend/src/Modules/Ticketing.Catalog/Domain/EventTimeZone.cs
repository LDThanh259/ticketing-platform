namespace Ticketing.Catalog.Domain;

/// <summary>
/// Múi giờ IANA của sự kiện và địa điểm. Mọi mốc lưu trong DB vẫn là UTC; múi giờ chỉ
/// cho client biết hiển thị giờ địa phương nào và cho báo cáo chia ngày theo lịch địa phương.
/// </summary>
public static class EventTimeZone
{
    /// <summary>Múi giờ mặc định: toàn bộ dữ liệu hiện có là sự kiện tại Việt Nam.</summary>
    public const string Default = "Asia/Ho_Chi_Minh";

    public const int MaxLength = 64;

    /// <summary>
    /// Trả id IANA đã kiểm tra; null/blank = <paramref name="fallback"/>. Chỉ nhận id IANA
    /// (có dấu "/" hoặc "UTC"), không nhận id Windows để giá trị lưu xuống giống nhau trên mọi máy.
    /// </summary>
    public static string Resolve(string? timeZone, string fallback = Default)
    {
        if (string.IsNullOrWhiteSpace(timeZone)) return fallback;
        var value = timeZone.Trim();
        if (value.Length > MaxLength || !(value.Contains('/') || value == "UTC")
            || !TimeZoneInfo.TryFindSystemTimeZoneById(value, out _))
            throw new ArgumentException($"Time zone '{value}' is not a valid IANA time zone.", nameof(timeZone));
        return value;
    }

    public static bool IsValid(string? timeZone)
    {
        try { Resolve(timeZone); return true; }
        catch (ArgumentException) { return false; }
    }
}
