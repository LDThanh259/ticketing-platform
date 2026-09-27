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

    /// <summary>
    /// Trần số bộ đếm được theo dõi. Vượt trần thì bộ đếm rảnh nhất bị loại (kèm dispose).
    /// Đặt 0 để tắt trần.
    /// </summary>
    public int MaxTrackedBudgets { get; set; } = 50_000;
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

        var budgets = new BudgetRegistry(window, cfg.MaxTrackedBudgets);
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
                // Policy nằm TRONG khoá bộ đếm: đọc và ghi là hai ngân sách khác nhau.
                // Nếu không, bộ đếm đầu tiên được tạo ra sẽ quyết định ngưỡng cho cả hai
                // (một GET đầu tiên sẽ khiến POST sau đó chạy với ngưỡng đọc rộng hơn).
                budgets.ForActor(policy, actor, actorLimit),
                budgets.ForIp(policy, ip, ipLimit),
                window));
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
    ///
    /// Khoá gồm CẢ policy: đọc và ghi là hai ngân sách riêng biệt, và bộ đếm được tạo
    /// ở lần truy cập ĐẦU TIÊN nên thứ tự request quyết định ngưỡng nếu thiếu policy
    /// trong khoá.
    /// </summary>
    private sealed class BudgetRegistry(TimeSpan window, int maxEntries)
    {
        private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private long _nextSweepAt;

        public Entry ForActor(string policy, string actor, int permit) =>
            Get(policy + "|a:" + actor, permit);

        public Entry ForIp(string policy, string ip, int permit) =>
            Get(policy + "|i:" + ip, permit);

        /// <summary>
        /// Vì sao KHÔNG dùng <c>MemoryCache.GetOrCreate</c>: hàm đó KHÔNG atomic — đã đo
        /// được 16 luồng gọi đồng thời cùng một key thì factory chạy 16 lần, tức 16
        /// <see cref="FixedWindowRateLimiter"/> riêng cho cùng một actor/IP. Mỗi instance
        /// mang một bộ đếm riêng nên burst đầu lọt qua gấp số luồng. Ở đây dùng
        /// <see cref="ConcurrentDictionary{TKey,TValue}"/>: factory có thể chạy nhiều
        /// lần nhưng mọi luồng đều nhận CÙNG một instance, và instance thua bị dispose ngay.
        ///
        /// Vì sao phải tự quét thay vì để cache tự hết hạn: mỗi limiter tạo một timer nạp
        /// lại permit. Nếu cache loại entry mà không dispose thì timer vẫn giữ limiter sống
        /// mãi, rò dần theo số actor/IP mới. Ở đây entry bị loại thì LUÔN được dispose.
        /// </summary>
        private Entry Get(string key, int permit)
        {
            if (_entries.TryGetValue(key, out var existing)) return existing.Touch();

            var created = new Entry(new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            {
                PermitLimit = permit,
                Window = window,
                // Không xếp hàng: vượt ngưỡng là 429 ngay. Giữ request trong hàng
                // rồi xả ra sau chỉ biến burst thành độ trễ mà không giảm tải.
                QueueLimit = 0,
                AutoReplenishment = true
            }));

            if (_entries.TryAdd(key, created))
            {
                Sweep();
                return created;
            }

            // Thua race: instance này không ai dùng, phải dispose để không rò timer.
            created.Dispose();
            return _entries[key].Touch();
        }

        /// <summary>
        /// Loại entry rảnh và luôn dispose limiter kèm theo. Có trần cứng <c>maxEntries</c>
        /// để một loạt IP/actor mới không làm bộ nhớ phình vô hạn trong lúc chờ đủ điều
        /// kiện rảnh. Quét tối đa một lần mỗi window để không quét O(n) trên mỗi lần miss.
        /// </summary>
        private void Sweep()
        {
            var now = Environment.TickCount64;
            if (now < Interlocked.Read(ref _nextSweepAt)) return;
            Interlocked.Exchange(ref _nextSweepAt, now + (long)window.TotalMilliseconds);

            var idleCutoff = TimeSpan.FromTicks(window.Ticks * 2);
            List<Entry>? survivors = null;

            foreach (var pair in _entries)
            {
                if (pair.Value.Idle <= idleCutoff)
                {
                    (survivors ??= new List<Entry>()).Add(pair.Value);
                    continue;
                }

                // Gỡ khỏi kho trước RỒI mới đo lại: nếu entry vừa được chạm trong lúc
                // quét thì trả lại, tránh dispose nhầm limiter đang được dùng.
                if (_entries.TryRemove(pair.Key, out var removed))
                {
                    if (removed.Idle <= idleCutoff && _entries.TryAdd(pair.Key, removed))
                        (survivors ??= new List<Entry>()).Add(removed);
                    else
                        removed.Dispose();
                }
            }

            if (maxEntries <= 0 || _entries.Count <= maxEntries || survivors is null) return;

            // Vẫn vượt trần: loại bỏ entry rảnh nhất trước.
            foreach (var entry in survivors.OrderByDescending(e => e.Idle).ToList())
            {
                if (_entries.Count <= maxEntries) break;
                var key = _entries.FirstOrDefault(p => ReferenceEquals(p.Value, entry)).Key;
                if (key is not null && _entries.TryRemove(key, out var removed)) removed.Dispose();
            }
        }

        internal sealed class Entry(FixedWindowRateLimiter limiter) : IDisposable
        {
            private long _lastTouch = Environment.TickCount64;

            public FixedWindowRateLimiter Limiter { get; } = limiter;

            /// <summary>Đánh dấu đang dùng. Gọi trên MỖI lần acquire, không chỉ lúc tạo
            /// partition — nếu không thì một partition sống lâu sẽ bị coi là rảnh và bị
            /// loại dù vẫn nhận request.</summary>
            public Entry Touch()
            {
                Interlocked.Exchange(ref _lastTouch, Environment.TickCount64);
                return this;
            }

            public TimeSpan Idle =>
                TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastTouch));

            public void Dispose() => Limiter.Dispose();
        }
    }

    /// <summary>
    /// Một request chỉ được đi tiếp khi vượt được CẢ ngân sách actor và ngân sách IP.
    ///
    /// Vòng đời partition: <c>PartitionedRateLimiter</c> của ASP.NET Core giữ một
    /// <c>Dictionary</c> partition và dọn theo <see cref="RateLimiter.IdleDuration"/> —
    /// trả null nghĩa là "không bao giờ idle", tức partition KHÔNG BAO GIỜ bị dọn. Vì
    /// khoá partition ghép actor + IP nên cardinality có thể lớn, nên ta báo idle theo
    /// SỐ LEASE ĐANG GIỮ thay vì hỏi lại limiter con (FixedWindowRateLimiter trả null
    /// sau khi từng cấp permit, không dùng làm tín hiệu đáng tin).
    ///
    /// Bộ đếm thật nằm ở <see cref="BudgetRegistry"/> nên việc dọn partition chỉ hủy
    /// object bọc, KHÔNG làm mất số đếm.
    /// </summary>
    private sealed class TwoBudgetLimiter(
        BudgetRegistry.Entry actor, BudgetRegistry.Entry ip, TimeSpan window) : RateLimiter
    {
        private int _outstanding;

        private FixedWindowRateLimiter ActorLimiter => actor.Limiter;
        private FixedWindowRateLimiter IpLimiter => ip.Limiter;

        /// <summary>
        /// Null khi còn lease đang giữ; ngược lại báo hết hạn sau một window không hoạt
        /// động để framework dọn partition.
        /// </summary>
        public override TimeSpan? IdleDuration =>
            Volatile.Read(ref _outstanding) == 0 ? window : null;

        public override RateLimiterStatistics GetStatistics()
        {
            var a = ActorLimiter.GetStatistics();
            var i = IpLimiter.GetStatistics();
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
            // Chạm BỘ ĐẾM trước khi dùng: registry loại entry rảnh, nếu chỉ chạm lúc tạo
            // partition thì một partition sống lâu sẽ bị loại dù vẫn nhận request.
            actor.Touch();
            ip.Touch();

            var actorLease = ActorLimiter.AttemptAcquire(leaseRequested);
            if (!actorLease.IsAcquired) return actorLease;

            var ipLease = IpLimiter.AttemptAcquire(leaseRequested);
            if (!ipLease.IsAcquired)
            {
                // FixedWindowRateLimiter KHÔNG hoàn permit khi lease được dispose — đã
                // kiểm chứng: acquire hết quota rồi dispose, lần acquire sau vẫn bị từ chối.
                // Nên permit của actor đã mất ở đây và KHÔNG có cách lấy lại: API
                // RateLimiter không cho "xem trước rồi mới trừ" (RateLimiterStatistics là
                // số liệu thống kê, đọc rồi hành động vẫn là race).
                //
                // Hệ quả đã được chấp nhận và ghim bằng test: một request bị chặn theo IP
                // vẫn tiêu hao một permit của actor. Điều này làm giới hạn CHẶT HƠN chứ
                // không lỏng hơn — không tạo đường lách. Lease actor vẫn phải dispose để
                // không rò tài nguyên.
                actorLease.Dispose();
                return ipLease;
            }

            // Giữ một lease đang sống: partition này chưa idle nên framework chưa dọn.
            Interlocked.Increment(ref _outstanding);
            return new BothLease(actorLease, ipLease, this);
        }

        private sealed class BothLease(RateLimitLease actor, RateLimitLease ip, TwoBudgetLimiter owner) : RateLimitLease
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
                    // Báo hết idle ngay khi không còn lease nào giữ, để partition được dọn.
                    Interlocked.Decrement(ref owner._outstanding);
                }
            }
        }
    }
}
