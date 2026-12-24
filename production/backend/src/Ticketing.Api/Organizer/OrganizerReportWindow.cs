using Ticketing.Core.Models.Paging;
using Ticketing.Api.Controllers;

namespace Ticketing.Api.Organizer;

/// <summary>
/// Chuẩn hoá khoảng ngày của báo cáo Organizer Center thành <c>[from, toExclusive)</c> theo UTC.
///
/// <para><b>Vì sao phải gắn nhãn UTC tường minh.</b> Giao diện gửi ngày từ
/// <c>&lt;input type="date"&gt;</c>, nên ASP.NET nhận về <see cref="DateTimeKind.Unspecified"/>.
/// Gọi <c>ToUniversalTime()</c> trên giá trị đó sẽ hiểu nó là GIỜ ĐỊA PHƯƠNG CỦA MÁY CHỦ — trên
/// máy chạy UTC+7, "01/10" hoá thành "30/09 17:00Z", lệch đúng một ngày và im lặng làm sai báo
/// cáo. Toàn bộ hợp đồng đã quy định ngày là UTC, nên kiểu không rõ phải được hiểu là UTC.</para>
/// </summary>
internal static class OrganizerReportWindow
{
    /// <summary>
    /// Trả về khoảng <c>[from, toExclusive)</c>. <c>to</c> mang nghĩa "tới hết ngày" nên mốc
    /// kết thúc là 00:00 UTC của ngày kế tiếp — cùng quy ước với <c>GET /api/catalog/events</c>.
    /// </summary>
    public static OrganizerWindowDto Resolve(DateTime? from, DateTime? to) => new(
        AsUtc(from),
        AsUtc(to)?.Date.AddDays(1));

    /// <summary>
    /// Như <see cref="Resolve(DateTime?, DateTime?)"/> nhưng <c>from</c>/<c>to</c> là NGÀY LỊCH của
    /// <paramref name="timeZoneId"/>: from = 00:00 địa phương ngày đó, toExclusive = 00:00 địa phương
    /// ngày sau <c>to</c>, đổi ra UTC. Giờ trong giá trị (nếu có) bị bỏ, chỉ lấy ngày.
    /// <c>timeZoneId</c> phải là IANA hợp lệ (người gọi đã kiểm tra).
    /// </summary>
    public static OrganizerWindowDto ResolveLocalDays(DateTime? from, DateTime? to, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        return new(
            from is DateTime f ? LocalMidnightUtc(f.Date, zone) : null,
            to is DateTime t ? LocalMidnightUtc(t.Date.AddDays(1), zone) : null)
        { TimeZone = timeZoneId };
    }

    /// <summary>00:00 địa phương → UTC; nếu nửa đêm rơi vào giờ bị nhảy (DST) thì lấy giờ hợp lệ đầu tiên.</summary>
    private static DateTime LocalMidnightUtc(DateTime date, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>Ngày không kèm offset luôn là UTC, không bao giờ là giờ máy chủ.</summary>
    public static DateTime? AsUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } => value,
        { Kind: DateTimeKind.Local } => value.Value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc),
    };
}