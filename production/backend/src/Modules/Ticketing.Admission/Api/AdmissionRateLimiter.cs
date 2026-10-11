using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace Ticketing.Admission.Api;

/// <summary>
/// Hạn mức quét được chốt: 30 lần online/phút, 30 request đồng bộ offline/phút và
/// 30 request tra trạng thái offline/phút cho mỗi staff.
///
/// <para>Staff đã xác thực có ngân sách riêng 30/phút cho check-in, đồng bộ và tra trạng thái.
/// Đồng bộ offline và tra trạng thái có bucket riêng; mỗi request đồng bộ tối đa 100 sự kiện.
/// Chỉ request chưa xác thực dùng ngân
/// sách IP 600/phút; vì vậy nhân viên ở nhiều cổng sau cùng NAT không chia nhau một xô.</para>
///
/// <para><b>Hạn chế đã biết (giống Booking và internal-confirm):</b> limiter sống trong
/// tiến trình, nên khi scale API ra N replica thì ngưỡng thực tế nhân lên theo N. Limiter
/// dùng store dùng chung (Redis) là việc khác, chưa có trong repo; đã ghi vào gate staging.</para>
/// </summary>
public sealed class AdmissionRateLimitOptions
{
    public const string SectionName = "Admission:RateLimit";

    /// <summary>Số lần quét tối đa mỗi phút cho MỘT staff.</summary>
    public int CheckInPerStaff { get; set; } = 30;

    /// <summary>Số request đồng bộ offline tối đa mỗi phút cho một staff; mỗi request tối đa 100 sự kiện.</summary>
    public int OfflineSyncPerStaff { get; set; } = 30;

    /// <summary>Số request tra trạng thái scan offline tối đa mỗi phút cho một staff.</summary>
    public int OfflineStatusPerStaff { get; set; } = 30;

    /// <summary>Trần theo IP chỉ cho request chưa xác thực.</summary>
    public int CheckInPerIp { get; set; } = 600;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Tên policy — endpoint tham chiếu hằng này nên đổi tên sẽ hỏng lúc build.</summary>
public static class AdmissionRateLimitPolicies
{
    /// <summary>Ngân sách theo staff.</summary>
    public const string CheckIn = "admission-checkin";

    /// <summary>Đồng bộ queue offline, vẫn partition theo actor đã xác thực.</summary>
    public const string OfflineSync = "admission-offline-sync";

    /// <summary>Tra trạng thái scan offline, với ngân sách tách khỏi việc đồng bộ queue.</summary>
    public const string OfflineStatus = "admission-offline-status";

}

public static class AdmissionRateLimiterSetup
{
    /// <summary>
    /// Request đã đăng nhập được partition theo staff; request chưa đăng nhập theo IP.
    /// Fixed-window limiter của ASP.NET Core giữ việc này trong một policy.
    /// </summary>
    public static void AddAdmissionRateLimitPolicies(
        this RateLimiterOptions options, IConfiguration configuration)
    {
        var cfg = configuration.GetSection(AdmissionRateLimitOptions.SectionName)
                       .Get<AdmissionRateLimitOptions>() ?? new AdmissionRateLimitOptions();
        var window = cfg.Window > TimeSpan.Zero ? cfg.Window : TimeSpan.FromMinutes(1);
        var perStaff = cfg.CheckInPerStaff > 0 ? cfg.CheckInPerStaff : 30;
        var perIp = cfg.CheckInPerIp > 0 ? cfg.CheckInPerIp : 600;
        var offlineSyncPerStaff = cfg.OfflineSyncPerStaff > 0 ? cfg.OfflineSyncPerStaff : 30;
        var offlineStatusPerStaff = cfg.OfflineStatusPerStaff > 0 ? cfg.OfflineStatusPerStaff : 30;

        options.AddPolicy(AdmissionRateLimitPolicies.CheckIn, httpContext =>
        {
            var staffId = httpContext.RequestServices
                .GetService<Ticketing.Core.Abstractions.ICurrentUserContext>()?.UserId;
            var isAuthenticated = staffId is Guid;
            var partitionKey = staffId is Guid id
                ? "staff:" + id.ToString("N")
                : "anonymous-ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            var permitLimit = isAuthenticated ? perStaff : perIp;

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                });
        });

        options.AddPolicy(AdmissionRateLimitPolicies.OfflineSync, httpContext =>
        {
            var staffId = httpContext.RequestServices
                .GetService<Ticketing.Core.Abstractions.ICurrentUserContext>()?.UserId;
            var isAuthenticated = staffId is Guid;
            var partitionKey = staffId is Guid id
                ? "staff:" + id.ToString("N")
                : "anonymous-ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            var permitLimit = isAuthenticated ? offlineSyncPerStaff : perIp;

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                });
        });

        options.AddPolicy(AdmissionRateLimitPolicies.OfflineStatus, httpContext =>
        {
            var staffId = httpContext.RequestServices
                .GetService<Ticketing.Core.Abstractions.ICurrentUserContext>()?.UserId;
            var isAuthenticated = staffId is Guid;
            var partitionKey = staffId is Guid id
                ? "staff:" + id.ToString("N")
                : "anonymous-ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            var permitLimit = isAuthenticated ? offlineStatusPerStaff : perIp;

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                });
        });
    }

    /// <summary>
}
