using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace Ticketing.Admission.Api;

/// <summary>
/// Ngưỡng chặn quét vé (D13 — đề xuất của agent, owner CHƯA chốt).
///
/// <para><b>120/phút theo staff</b>: một người quét bằng tay (hoặc một máy quét cầm tay) không
/// vượt quá con số này ở giờ cao điểm; dư ra nhiều là dấu hiệu script lặp vé hoặc scanner bị
/// kẹt trong vòng retry. <b>600/phút theo IP</b> chỉ là trần sàn cho cả cửa: một IP có thể
/// phục vụ nhiều máy quét sau NAT (rất phổ biến ở cổng vé), nên ngưỡng IP phải rộng hơn hẳn
/// ngưỡng staff — nếu không, một rạp quán có 20 tablet trong cùng mạng sẽ bị chặn oan.</para>
///
/// <para>Hai ngưỡng cùng áp và phải vượt CẢ HAI. Đổi tài khoản không lách được ngưỡng staff;
/// đổi IP không lách được ngưỡng IP.</para>
///
/// <para><b>Hạn chế đã biết (giống Booking và internal-confirm):</b> limiter sống trong
/// tiến trình, nên khi scale API ra N replica thì ngưỡng thực tế nhân lên theo N. Limiter
/// dùng store dùng chung (Redis) là việc khác, chưa có trong repo; đã ghi vào gate staging.</para>
/// </summary>
public sealed class AdmissionRateLimitOptions
{
    public const string SectionName = "Admission:RateLimit";

    /// <summary>Số lần quét tối đa mỗi phút cho MỘT staff.</summary>
    public int CheckInPerStaff { get; set; } = 120;

    /// <summary>Trần sàn theo IP cho toàn bộ staff phía sau cùng IP/NAT.</summary>
    public int CheckInPerIp { get; set; } = 600;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Tên policy — endpoint tham chiếu hằng này nên đổi tên sẽ hỏng lúc build.</summary>
public static class AdmissionRateLimitPolicies
{
    /// <summary>Ngân sách theo staff.</summary>
    public const string CheckIn = "admission-checkin";

    /// <summary>Ngân sách theo IP (baseline cổng).</summary>
    public const string CheckInIp = "admission-checkin-ip";
}

public static class AdmissionRateLimiterSetup
{
    /// <summary>
    /// Đăng ký hai policy check-in vào limiter có sẵn của host. Dùng fixed window sẵn có của
    /// ASP.NET Core thay vì viết limiter riêng: ngưỡng đơn giản, và mã ít hơn nhiều so với một
    /// bộ đếm tự quản — sai sót của bộ đếm tự quản là sai số pháp lý của cổng vé.
    /// </summary>
    public static void AddAdmissionRateLimitPolicies(
        this RateLimiterOptions options, IConfiguration configuration)
    {
        var cfg = configuration.GetSection(AdmissionRateLimitOptions.SectionName)
                       .Get<AdmissionRateLimitOptions>() ?? new AdmissionRateLimitOptions();
        var window = cfg.Window > TimeSpan.Zero ? cfg.Window : TimeSpan.FromMinutes(1);
        var perStaff = cfg.CheckInPerStaff > 0 ? cfg.CheckInPerStaff : 120;
        var perIp = cfg.CheckInPerIp > 0 ? cfg.CheckInPerIp : 600;

        options.AddPolicy(AdmissionRateLimitPolicies.CheckIn, httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                StaffKey(httpContext),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = perStaff,
                    Window = window,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                }));

        options.AddPolicy(AdmissionRateLimitPolicies.CheckInIp, httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                // RemoteIpAddress chỉ đúng sau ForwardedHeadersMiddleware với danh sách proxy
                // tin cậy; không có proxy thì đây là IP socket thật, tức client tự gửi
                // X-Forwarded-For cũng không đổi được partition key.
                "ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = perIp,
                    Window = window,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                }));
    }

    /// <summary>
    /// Partition theo staff đã đăng nhập. Lấy qua <c>ICurrentUserContext</c> — cùng abstraction
    /// các endpoint khác dùng — chứ không đọc header/claim tùy ý, để client không tự chọn được
    /// partition key để né quota.
    ///
    /// <para>Endpoint có <c>RequireAuthorization()</c> và <c>UseRateLimiter</c> chạy SAU
    /// <c>SessionAuthenticationMiddleware</c>, nên tại đây đã có user. Nếu không có (ví dụ test
    /// dựng app một mình), rơi về IP để vẫn có trần nào đó chứ không bỏ trần.</para>
    /// </summary>
    private static string StaffKey(HttpContext httpContext) =>
        httpContext.RequestServices.GetService<Ticketing.Core.Abstractions.ICurrentUserContext>()?.UserId is Guid id
            ? "staff:" + id.ToString("N")
            : "staff:anon:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
}