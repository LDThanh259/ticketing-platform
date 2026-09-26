using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Booking.Api;

/// <summary>
/// Ngưỡng rate limit cho public Booking API. Đọc từ cấu hình
/// <c>Booking:RateLimit</c> — KHÔNG hard-code trong endpoint, để mỗi môi trường
/// chọn ngưỡng phù hợp mà không cần sửa code.
///
/// Lý do chọn giá trị mặc định (chi tiết ở docs/module-booking/02-ky-thuat.md):
///   Write 20/phút theo actor — người mua thật không tạo hơn vài hold/order mỗi phút;
///   con số này chặn script spam mà vẫn để bấm lại bình thường.
///   Write 120/phút theo IP — một IP có thể phục vụ nhiều tài khoản (quán vé, máy POS,
///   NAT) nên ngưỡng IP rộng hơn ngưỡng actor. Vì cả hai cùng áp, tài khoản đơn lẻ vẫn bị
///   chặn ở ngưỡng actor kể cả khi đổi IP, và một IP không gánh nổi nhiều tài khoản.
///
/// Hạn chế đã biết: limiter sống TRONG TIẾN TRÌNH. Scale API ra nhiều replica thì mỗi
/// replica có bộ đếm riêng và ngưỡng thực tế nhân lên theo số replica. Giới hạn toàn cục
/// cần limiter dùng store dùng chung (Redis) — repo chưa có, xem gate còn mở trong report.
/// </summary>
public sealed class BookingRateLimitOptions
{
    public const string SectionName = "Booking:RateLimit";

    public int WritePermitPerActor { get; set; } = 20;
    public int WritePermitPerIp { get; set; } = 120;
    public int ReadPermitPerActor { get; set; } = 120;
    public int ReadPermitPerIp { get; set; } = 600;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Tên policy — BookingPublicEndpoints tham chiếu trực tiếp hằng này, nên đổi tên sẽ
/// làm hỏng compile ở endpoint thay vì hỏng lúc chạy.
/// </summary>
public static class BookingRateLimitPolicies
{
    public const string Write = "booking-write";
    public const string Read = "booking-read";
}

public static class BookingRateLimiterSetup
{
    public static IServiceCollection AddBookingRateLimiter(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<BookingRateLimitOptions>(configuration.GetSection(BookingRateLimitOptions.SectionName));
        return services;
    }

    /// <summary>
    /// Đăng ký policy read/write vào limiter đã có sẵn trong <c>AddRateLimiter</c>.
    /// Mỗi policy gồm HAI ngân sách: một theo actor, một theo IP, phải vượt cả hai.
    /// </summary>
    public static void AddBookingRateLimitPolicies(
        this RateLimiterOptions options, IConfiguration configuration)
    {
        var cfg = configuration.GetSection(BookingRateLimitOptions.SectionName).Get<BookingRateLimitOptions>()
                  ?? new BookingRateLimitOptions();
        var window = cfg.Window > TimeSpan.Zero ? cfg.Window : TimeSpan.FromMinutes(1);

        var budgets = new BudgetRegistry(window);
        Add(options, BookingRateLimitPolicies.Write, cfg.WritePermitPerActor, cfg.WritePermitPerIp, window, budgets);
        Add(options, BookingRateLimitPolicies.Read, cfg.ReadPermitPerActor, cfg.ReadPermitPerIp, window, budgets);

        // Rejection mặc định của ASP.NET Core là text thuần, lệch với Problem Details mà
        // mọi endpoint khác trong repo trả về. Ghi đè để 429 cùng shape với phần còn lại.
        options.OnRejected = async (rejected, _) =>
        {
            if (rejected.HttpContext.Response.HasStarted) return;

            // Retry-After lấy từ lease thật (fixed window) thay vì nhét số cứng: client biết
            // chính xác cần chờ bao lâu. Body giống hệt nhau dù vượt ngưỡng actor hay IP,
            // nên 429 không tiết lộ thêm thông tin nào.
            var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var ra)
                ? Math.Ceiling(ra.TotalSeconds)
                : Math.Ceiling(window.TotalSeconds);

            rejected.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Clamp(retryAfter, 1, 3600)).ToString();

            await ApiProblem.WriteAsync(
                rejected.HttpContext,
                StatusCodes.Status429TooManyRequests,
                BusinessErrorCodes.RateLimited,
                "Too many requests. Please try again later.");
        };
    }

    private static void Add(
        RateLimiterOptions options, string policy,
        int actorLimit, int ipLimit, TimeSpan window, BudgetRegistry budgets)
    {
        options.AddPolicy(policy, httpContext =>
        {
            // Actor lấy từ claims/session qua đúng abstraction các endpoint dùng
            // (ICurrentUserContext) — KHÔNG đọc từ body/header tùy ý, nên client không
            // tự chọn được partition key để né quota.
            var actor = ActorKey(httpContext);
            var ip = IpKey(httpContext);

            return RateLimitPartition.Get(actor + "|" + ip, _ => (RateLimiter)new TwoBudgetLimiter(
                budgets.ForActor(actor, actorLimit),
                budgets.ForIp(ip, ipLimit)));
        });
    }

    private static string ActorKey(HttpContext httpContext) =>
        httpContext.RequestServices.GetService<Core.Abstractions.ICurrentUserContext>()?.UserId is Guid id
            ? "actor:" + id
            : "actor:anon:" + IpKey(httpContext);

    /// <summary>
    /// RemoteIpAddress CHỈ đúng khi đã qua ForwardedHeadersMiddleware với danh sách proxy
    /// tin cậy. Không cấu hình proxy nào thì Program.cs bỏ qua middleware đó và
    /// RemoteIpAddress là IP socket thật — nên X-Forwarded-For tự gửi của client không thể
    /// đổi partition key.
    /// </summary>
    private static string IpKey(HttpContext httpContext) =>
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "ip:unknown";

    /// <summary>
    /// Kho bộ đếm dùng chung cho policy read và write. Bộ đếm PHẢI được chia sẻ theo key
    /// (actor / IP) chứ không tạo mới mỗi partition: nếu mỗi cặp (actor, ip) có một bộ đếm
    /// IP riêng thì đổi tài khoản trên cùng một IP sẽ reset ngân sách IP — mất hết ý nghĩa.
    /// Cache trượt để key rác không tích tụ vô hạn trong tiến trình.
    /// </summary>
    private sealed class BudgetRegistry(TimeSpan window)
    {
        private readonly MemoryCache _cache = new(new MemoryCacheOptions
        {
            SizeLimit = 50_000,
            ExpirationScanFrequency = TimeSpan.FromMinutes(1)
        });

        public FixedWindowRateLimiter ForActor(string actor, int permit) => Get("a:" + actor, permit);
        public FixedWindowRateLimiter ForIp(string ip, int permit) => Get("i:" + ip, permit);

        private FixedWindowRateLimiter Get(string key, int permit) =>
            _cache.GetOrCreate(key, entry =>
            {
                entry.SetSize(1);
                entry.SlidingExpiration = window + window;
                return new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permit,
                    Window = window,
                    // Không xếp hàng: vượt ngưỡng là 429 ngay. Giữ request trong hàng
                    // rồi xả ra sau chỉ biến burst thành độ trễ mà không giảm tải.
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            })!;
    }

    /// <summary>
    /// Một request chỉ được đi tiếp khi vượt được CẢ ngân sách actor và ngân sách IP.
    /// </summary>
    private sealed class TwoBudgetLimiter(FixedWindowRateLimiter actor, FixedWindowRateLimiter ip) : RateLimiter
    {
        public override TimeSpan? IdleDuration => null;

        public override RateLimiterStatistics GetStatistics()
        {
            var a = actor.GetStatistics();
            var i = ip.GetStatistics();
            if (a is null) return i ?? new RateLimiterStatistics();
            if (i is null) return a;

            return new RateLimiterStatistics
            {
                // Hệ số chặn thực tế là phần hạn chặt hơn của hai ngân sách.
                CurrentAvailablePermits = Math.Min(a.CurrentAvailablePermits, i.CurrentAvailablePermits),
                TotalSuccessfulLeases = a.TotalSuccessfulLeases + i.TotalSuccessfulLeases,
                TotalFailedLeases = a.TotalFailedLeases + i.TotalFailedLeases
            };
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(
            int leaseRequested, CancellationToken cancellationToken) =>
            new(AttemptAcquireCore(leaseRequested));

        protected override RateLimitLease AttemptAcquireCore(int leaseRequested)
        {
            var actorLease = actor.AttemptAcquire(leaseRequested);
            if (!actorLease.IsAcquired) return actorLease;

            var ipLease = ip.AttemptAcquire(leaseRequested);
            if (!ipLease.IsAcquired)
            {
                // Trả lease của actor về cho request đã bị chặn: không hao thêm ngân sách actor.
                actorLease.Dispose();
                return ipLease;
            }

            return new BothLease(actorLease, ipLease);
        }

        private sealed class BothLease(RateLimitLease actor, RateLimitLease ip) : RateLimitLease
        {
            private int _disposed;

            public override bool IsAcquired => actor.IsAcquired && ip.IsAcquired;

            public override IEnumerable<string> MetadataNames =>
                actor.MetadataNames.Concat(ip.MetadataNames).Distinct();

            public override bool TryGetMetadata(string metadataName, out object? metadata) =>
                actor.TryGetMetadata(metadataName, out metadata)
                || ip.TryGetMetadata(metadataName, out metadata);

            protected override void Dispose(bool disposing)
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    actor.Dispose();
                    ip.Dispose();
                }
            }
        }
    }
}
