using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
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
/// Có Postgres thì hai ngân sách được cập nhật nguyên tử trong store dùng chung, nên
/// nhiều replica vẫn áp cùng một hạn mức. Không có Postgres (chế độ dev/test) thì dùng
/// bộ đếm trong tiến trình; khi đó giới hạn chỉ có hiệu lực trên từng replica.
/// </summary>
public sealed class BookingRateLimitOptions
{
    public const string SectionName = "Booking:RateLimit";

    public int WritePermitPerActor { get; set; } = 20;
    public int WritePermitPerIp { get; set; } = 120;
    public int ReadPermitPerActor { get; set; } = 120;
    public int ReadPermitPerIp { get; set; } = 600;

    /// <summary>
    /// Cho phép tắt rate limit booking (chỉ dùng cho stack demo local, ví dụ script tạo
    /// 45 đơn liên tục). Mặc định true — production không đổi hành vi.
    /// </summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Trần MỀM của số bộ đếm được theo dõi. Vượt trần thì kho quét thu gom thường xuyên
    /// hơn, nhưng KHÔNG loại một bộ đếm còn hoạt động — loại bộ đếm còn sống nghĩa là
    /// request sau tạo bộ đếm mới với quota mới, tức nới giới hạn đúng lúc tải cao.
    /// Bộ nhớ vẫn có trần thực tế: số entry tăng theo tốc độ key mới × 2 window.
    /// Đặt 0 để tắt phần "quét nhanh hơn khi vượt trần".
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
        var sharedStoreEnabled = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("Postgres"));
        // Enabled=false -> ngân sách gần như vô hạn (vẫn giữ policy để endpoint resolve được).
        var actorWrite = cfg.Enabled ? cfg.WritePermitPerActor : int.MaxValue;
        var ipWrite = cfg.Enabled ? cfg.WritePermitPerIp : int.MaxValue;
        var actorRead = cfg.Enabled ? cfg.ReadPermitPerActor : int.MaxValue;
        var ipRead = cfg.Enabled ? cfg.ReadPermitPerIp : int.MaxValue;
        Add(options, BookingRateLimitPolicies.Write, actorWrite, ipWrite, window, budgets, sharedStoreEnabled);
        Add(options, BookingRateLimitPolicies.Read, actorRead, ipRead, window, budgets, sharedStoreEnabled);
        // Rejection mặc định của ASP.NET Core là text thuần, lệch với Problem Details mà
        // mọi endpoint khác trong repo trả về. Ghi đè để 429 cùng shape với phần còn lại.
        options.OnRejected = async (rejected, _) =>
        {
            if (rejected.HttpContext.Response.HasStarted) return;

            if (rejected.Lease.TryGetMetadata(BookingLease.StoreUnavailableMetadata, out var storeUnavailable)
                && storeUnavailable is true)
            {
                await ApiProblem.WriteAsync(
                    rejected.HttpContext,
                    StatusCodes.Status503ServiceUnavailable,
                    BusinessErrorCodes.DependencyUnavailable,
                    "Booking rate limiting is temporarily unavailable.");
                return;
            }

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
        int actorLimit, int ipLimit, TimeSpan window, BudgetRegistry budgets, bool sharedStoreEnabled)
    {
        options.AddPolicy(policy, httpContext =>
        {
            // Actor lấy từ claims/session qua đúng abstraction các endpoint dùng
            // (ICurrentUserContext) — KHÔNG đọc từ body/header tùy ý, nên client không
            // tự chọn được partition key để né quota.
            var actor = ActorKey(httpContext);
            var ip = IpKey(httpContext);

            return RateLimitPartition.Get(actor + "|" + ip, _ => sharedStoreEnabled
                ? new PostgresTwoBudgetLimiter(
                    httpContext.RequestServices.GetRequiredService<PostgresBookingRateLimitStore>(),
                    budgets, policy, actor, ip, actorLimit, ipLimit, window,
                    httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("BookingRateLimiter"))
                : new TwoBudgetLimiter(
                    // Policy nằm TRONG khoá bộ đếm: đọc và ghi là hai ngân sách khác nhau.
                    // Nếu không, bộ đếm đầu tiên được tạo ra sẽ quyết định ngưỡng cho cả hai
                    // (một GET đầu tiên sẽ khiến POST sau đó chạy với ngưỡng đọc rộng hơn).
                    budgets, policy, actor, ip, actorLimit, ipLimit, window));
        });
    }

    private sealed class PostgresTwoBudgetLimiter(
        PostgresBookingRateLimitStore store, BudgetRegistry budgets, string policy, string actor, string ip,
        int actorLimit, int ipLimit, TimeSpan window, ILogger logger) : RateLimiter
    {
        public override TimeSpan? IdleDuration => window;

        public override RateLimiterStatistics GetStatistics() => new();

        // ASP.NET Core's rate limiting middleware first calls AttemptAcquire and falls
        // back to AcquireAsync when the synchronous lease is not acquired. Postgres is
        // the source of truth for this limiter, so the sync probe must not consume a
        // permit or throw; the async path below performs the actual acquisition.
        protected override RateLimitLease AttemptAcquireCore(int leaseRequested) =>
            new BookingLease(false, null);

        protected override async ValueTask<RateLimitLease> AcquireAsyncCore(
            int leaseRequested, CancellationToken cancellationToken)
        {
            if (leaseRequested != 1) return new BookingLease(false, null);

            // Local budgets are a cheap first line: abusive requests stop here before
            // touching the shared counter rows. PostgreSQL remains the cross-replica cap.
            if (!budgets.ForActor(policy, actor, actorLimit).Budget.TryAcquire(1)
                || !budgets.ForIp(policy, ip, ipLimit).Budget.TryAcquire(1))
                return new BookingLease(false, null);

            try
            {
                var result = await store.ConsumeAsync(
                    policy, actor, ip, actorLimit, ipLimit, window, cancellationToken);
                return new BookingLease(result.Allowed, result.RetryAfter);
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                logger.LogError(ex, "Shared Booking rate limit store failed; rejecting request.");
                return BookingLease.StoreUnavailable;
            }
        }
    }

    private sealed class BookingLease(bool acquired, TimeSpan? retryAfter, bool storeUnavailable = false) : RateLimitLease
    {
        public const string StoreUnavailableMetadata = "ticketing.booking.rate-limit-store-unavailable";
        private static readonly string[] RetryAfterNames = [MetadataName.RetryAfter.Name];
        private static readonly string[] UnavailableNames = [StoreUnavailableMetadata];
        public static BookingLease StoreUnavailable { get; } = new(false, null, true);

        public override bool IsAcquired => acquired;

        public override IEnumerable<string> MetadataNames =>
            storeUnavailable ? UnavailableNames : retryAfter.HasValue ? RetryAfterNames : Array.Empty<string>();

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            if (storeUnavailable && metadataName == StoreUnavailableMetadata)
            {
                metadata = true;
                return true;
            }
            if (retryAfter.HasValue && metadataName == MetadataName.RetryAfter.Name)
            {
                metadata = retryAfter.Value;
                return true;
            }

            metadata = null;
            return false;
        }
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
        private int _sweeping;

        public Entry ForActor(string policy, string actor, int permit) =>
            Get(policy + "|a:" + actor, permit);

        public Entry ForIp(string policy, string ip, int permit) =>
            Get(policy + "|i:" + ip, permit);

        public Entry? FindActor(string policy, string actor) =>
            _entries.TryGetValue(policy + "|a:" + actor, out var entry) ? entry : null;

        public Entry? FindIp(string policy, string ip) =>
            _entries.TryGetValue(policy + "|i:" + ip, out var entry) ? entry : null;

        /// <summary>
        /// Tra cứu, hoặc tạo nếu chưa có. Vòng lặp thay vì indexer: <c>TryAdd</c> có thể
        /// thất bại vì một luồng khác vừa thêm cùng key, rồi key đó biến mất trước khi ta
        /// đọc lại (sweep của luồng đó gỡ nó) — <c>_entries[key]</c> sẽ ném
        /// <see cref="KeyNotFoundException"/> và biến một request thành 500. Lặp lại
        /// tra cứu là cách đúng: trạng thái luôn được đọc lại từ dictionary.
        ///
        /// Vì sao KHÔNG dùng <c>MemoryCache.GetOrCreate</c>: hàm đó KHÔNG atomic — đã đo
        /// được 16 luồng gọi đồng thời cùng một key thì factory chạy 16 lần, tức 16 bộ đếm
        /// riêng cho cùng một actor/IP. Mỗi instance mang một bộ đếm riêng nên burst đầu
        /// lọt qua gấp số luồng. Ở đây dùng <see cref="ConcurrentDictionary{TKey,TValue}"/>:
        /// factory có thể chạy nhiều lần nhưng mọi luồng đều nhận CÙNG một instance.
        /// </summary>
        private Entry Get(string key, int permit)
        {
            // Quét trước, không phải sau khi thêm: entry mà ta sắp trả về không nên bị
            // chính lần quét này gỡ mất. Điều kiện gỡ chỉ là "hết hạn", nên entry vừa tạo
            // không bao giờ bị gỡ.
            Sweep();

            while (true)
            {
                // TryTouch trả false nghĩa là entry vừa được sweep đánh dấu hết hạn và đang
                // bị gỡ — bỏ qua nó, lấy bộ đếm mới. Lấy bản cũ đi sẽ tạo ra hai ngân sách
                // cùng sống cho một key.
                if (_entries.TryGetValue(key, out var existing) && existing.TryTouch()) return existing;

                // Không cần Dispose cho bản thua race: bộ đếm không giữ timer hay handle.
                var created = new Entry(new FixedWindowBudget(permit, window));
                if (_entries.TryAdd(key, created)) return created;
            }
        }

        /// <summary>
        /// Loại entry ĐÃ HẾT HẠN. CÓ CHỈ GỠ KHỎI KHO, KHÔNG BAO GIỜ DISPOSE.
        ///
        /// Đây là điểm mấu chốt của thiết kế: một entry vừa bị gỡ vẫn có thể đang được một
        /// partition đã tạo từ trước dùng. Nếu dispose ở đây thì request đó gặp
        /// <see cref="ObjectDisposedException"/> và thành 500. Bộ đếm không giữ timer hay
        /// handle nào nên khi không còn tham chiếu, GC tự thu hồi — gỡ là đủ và an toàn.
        ///
        /// KHÔNG BAO GIỜ loại một entry còn đang hoạt động, kể cả khi vượt trần. Lý do:
        /// loại một ngân sách còn sống nghĩa là request kế tiếp tạo bộ đếm mới với quota
        /// mới — tức CHÍNH khi tải cao và kho đông nhất thì giới hạn lại bị nới. Đánh đổi
        /// đó tệ hơn nhiều so với việc kho phình thêm một chút, nên
        /// <c>MaxTrackedBudgets</c> là trần MỀM: nó chỉ quyết định quét bao lâu một lần,
        /// không phải quyết định loại entry nào.
        ///
    /// Ràng buộc bộ nhớ thực tế vẫn có: số entry tăng theo tốc độ key mới × 2 window,
    /// và mỗi entry chỉ vài chục byte. Đường production dùng Postgres thay cho registry này.
        ///
        /// CHỈ MỘT SWEEP CHẠY MỘT LẦN. Cờ <c>_sweeping</c> là mutex thật: throttle bên
        /// dưới dùng check-rồi-ghi mốc nên KHÔNG chặn được hai sweep chạy song song. Với
        /// hai sweep cùng lúc, cả hai có thể đã thấy cùng một entry hết hạn; sweep thứ hai
        /// gỡ nhầm entry MỚI vừa được tạo thay thế tại cùng key rồi thêm lại entry cũ —
        /// lần thêm lại thất bại vì key đã có người mới. Kết quả là hai ngân sách cùng
        /// sống cho một key và quota bị chia đôi.
        /// </summary>
        private void Sweep()
        {
            // Mutex: chỉ một sweep tại một thời điểm. Cờ phải được BẢO VỆ quanh cả thân
            // vòng lặp, không chỉ quanh lúc lấy mốc thời gian.
            if (Interlocked.CompareExchange(ref _sweeping, 1, 0) != 0) return;

            try
            {
                var now = Environment.TickCount64;

                // Vượt trần thì quét nhanh hơn để kịp thu hồi; dưới trần thì mỗi window
                // một lần là đủ.
                var overCap = maxEntries > 0 && _entries.Count > maxEntries;
                var interval = overCap
                    ? Math.Max(1, (long)window.TotalMilliseconds / 10)
                    : (long)window.TotalMilliseconds;
                if (now < Interlocked.Read(ref _nextSweepAt)) return;
                Interlocked.Exchange(ref _nextSweepAt, now + interval);

                var idleCutoffMs = window.TotalMilliseconds * 2;

                foreach (var pair in _entries)
                {
                    // Đánh dấu "hết hạn, được phép loại" và kiểm tra rảnh TRONG CÙNG MỘT
                    // khoá với Touch(), để không thể loại một entry vừa được chạm.
                    if (!pair.Value.TryRetire(idleCutoffMs)) continue;

                    // Gỡ CHÍNH entry vừa kiểm tra: khớp cả key lẫn value, nên không bao giờ
                    // gỡ nhầm entry khác vừa được tạo tại cùng key.
                    var removed = ((ICollection<KeyValuePair<string, Entry>>)_entries).Remove(pair);

                    // Gỡ hỏng thì phải bỏ dấu "hết hạn" lại, nếu không entry ấy nằm lại
                    // trong kho ở trạng thái không ai chạm được nữa và Get sẽ quay vòng
                    // vô tận.
                    if (!removed) pair.Value.Unretire();
                }
            }
            finally
            {
                Volatile.Write(ref _sweeping, 0);
            }
        }

        internal sealed class Entry(FixedWindowBudget budget)
        {
            private readonly object _gate = new();
            private long _lastTouch = Environment.TickCount64;
            private bool _retired;

            public FixedWindowBudget Budget { get; } = budget;

            /// <summary>
            /// Đánh dấu đang dùng. Gọi trên MỖI lần tra cứu, không chỉ lúc tạo partition —
            /// nếu không thì một partition sống lâu sẽ bị coi là rảnh và bị loại dù vẫn
            /// nhận request.
            ///
            /// Trả false nếu entry đã bị đánh dấu hết hạn: lúc đó KHÔNG được dùng nữa,
            /// vì sweep đang gỡ nó và người gọi phải lấy bộ đếm mới thay vì giữ một bộ
            /// đếm đã rời khỏi kho (hai bộ đếm một key là quota bị chia đôi).
            /// </summary>
            public bool TryTouch()
            {
                lock (_gate)
                {
                    if (_retired) return false;
                    _lastTouch = Environment.TickCount64;
                    return true;
                }
            }

            /// <summary>
            /// Đánh dấu entry là hết hạn để được gỡ. Trả false nếu nó vừa được chạm, hoặc
            /// đã bị đánh dấu từ trước.
            /// </summary>
            public bool TryRetire(double idleCutoffMs)
            {
                lock (_gate)
                {
                    if (_retired) return false;
                    if (Environment.TickCount64 - _lastTouch <= idleCutoffMs) return false;
                    _retired = true;
                    return true;
                }
            }

            /// <summary>Bỏ dấu hết hạn khi gỡ khỏi kho không thành công.</summary>
            public void Unretire()
            {
                lock (_gate) { _retired = false; }
            }
        }
    }

    /// <summary>
    /// Bộ đếm fixed-window tự viết.
    ///
    /// KHÔNG dùng <see cref="FixedWindowRateLimiter"/> vì bản đó với
    /// <c>AutoReplenishment = true</c> tạo một timer nạp lại permit, và timer giữ limiter
    /// sống mãi. Muốn dọn thì phải <c>Dispose</c>, mà <c>Dispose</c> khi đang có request
    /// dùng sẽ ném <see cref="ObjectDisposedException"/> ra ngoài thành 500 — đúng cái lỗi
    /// mà một registry phải tự quét rất dễ mắc phải.
    ///
    /// Ở đây không có timer: sang window mới thì bộ đếm tự đầy lại khi có request chạm
    /// tới. Không có timer nghĩa là không có gì để dispose, nên loại entry khỏi kho luôn an
    /// toàn với request đang chạy và không rò tài nguyên.
    /// </summary>
    private sealed class FixedWindowBudget
    {
        private readonly int _permitLimit;
        private readonly long _windowMs;
        private readonly object _gate = new();
        private int _available;
        private long _windowEndsAt;
        private long _granted;
        private long _rejected;

        public FixedWindowBudget(int permitLimit, TimeSpan window)
        {
            _permitLimit = permitLimit;
            _windowMs = Math.Max(1, (long)window.TotalMilliseconds);
            _available = permitLimit;
            _windowEndsAt = Environment.TickCount64 + _windowMs;
        }

        /// <summary>Không xếp hàng: hết permit là từ chối ngay (chính là 429).</summary>
        public bool TryAcquire(int requested)
        {
            lock (_gate)
            {
                var now = Environment.TickCount64;
                if (now >= _windowEndsAt)
                {
                    // Nhảy thẳng tới đầu window hiện hành, bỏ qua các window đã trôi qua.
                    _windowEndsAt += ((now - _windowEndsAt) / _windowMs + 1) * _windowMs;
                    _available = _permitLimit;
                }

                if (requested < 1 || requested > _available)
                {
                    _rejected++;
                    return false;
                }

                _available -= requested;
                _granted++;
                return true;
            }
        }

        public RateLimiterStatistics GetStatistics()
        {
            lock (_gate)
            {
                return new RateLimiterStatistics
                {
                    CurrentAvailablePermits = _available,
                    TotalSuccessfulLeases = _granted,
                    TotalFailedLeases = _rejected
                };
            }
        }
    }

    /// <summary>
    /// Một request chỉ được đi tiếp khi vượt được CẢ ngân sách actor và ngân sách IP.
    ///
    /// Vòng đời partition: <c>PartitionedRateLimiter</c> của ASP.NET Core giữ một
    /// <c>Dictionary</c> partition và dọn theo <see cref="RateLimiter.IdleDuration"/> —
    /// trả null nghĩa là "không bao giờ idle", tức partition KHÔNG BAO GIỜ bị dọn. Vì
    /// khoá partition ghép actor + IP nên cardinality có thể lớn, nên ta báo idle theo
    /// SỐ LEASE ĐANG GIỮ thay vì hỏi lại limiter con.
    ///
    /// Bộ đếm thật nẽi ở <see cref="BudgetRegistry"/> và được TRA CỨU LẠI ở mỗi lần
    /// acquire, không giữ tham chiếu cố định từ lúc tạo partition. Lý do: kho có thể đã
    /// gỡ entry; giữ tham chiếu cũ nghĩa là partition dùng một bộ đếm tách rời với các
    /// partition mới của cùng actor/IP.
    /// </summary>
    private sealed class TwoBudgetLimiter(
        BudgetRegistry budgets, string policy, string actor, string ip,
        int actorLimit, int ipLimit, TimeSpan window) : RateLimiter
    {
        private int _outstanding;

        /// <summary>
        /// Null khi còn lease đang giữ; ngược lại báo hết hạn sau một window không hoạt
        /// động để framework dọn partition.
        /// </summary>
        public override TimeSpan? IdleDuration =>
            Volatile.Read(ref _outstanding) == 0 ? window : null;

        public override RateLimiterStatistics GetStatistics()
        {
            // Find chứ không phải Get: đọc số liệu không được tạo mới bộ đếm cho một
            // partition chưa từng có traffic.
            var a = budgets.FindActor(policy, actor)?.Budget.GetStatistics();
            var i = budgets.FindIp(policy, ip)?.Budget.GetStatistics();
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
            // Tra cứu lại ở MỖI lần acquire: vừa để dùng bộ đếm hiện hành của kho, vừa
            // chạm nó để kho không loại nhầm một ngân sách đang chạy.
            var actorBudget = budgets.ForActor(policy, actor, actorLimit).Budget;
            var ipBudget = budgets.ForIp(policy, ip, ipLimit).Budget;

            if (!actorBudget.TryAcquire(leaseRequested)) return RejectedLease.Instance;

            if (!ipBudget.TryAcquire(leaseRequested))
            {
                // KHÔNG HOÀN được permit của actor. Đã kiểm chứng trên
                // FixedWindowRateLimiter: acquire hết quota rồi dispose lease, lần acquire
                // sau vẫn bị từ chối. Bộ đếm ở đây cũng vậy — nó chỉ có một con số, không
                // có khái niệm hoàn. API RateLimiter cũng không cho "xem trước rồi mới
                // trừ" (RateLimiterStatistics là số liệu thống kê, đọc rồi hành động vẫn
                // là race).
                //
                // Hệ quả đã được chấp nhận và ghim bằng test: một request bị chặn theo IP
                // vẫn tiêu hao một permit của actor. Điều này làm giới hạn CHẶT HƠN chứ
                // không lỏng hơn — không tạo đường lách.
                return RejectedLease.Instance;
            }

            // Giữ một lease đang sống: partition này chưa idle nên framework chưa dọn.
            Interlocked.Increment(ref _outstanding);
            return new BothLease(this);
        }

        private sealed class RejectedLease : RateLimitLease
        {
            public static readonly RejectedLease Instance = new();

            public override bool IsAcquired => false;

            public override IEnumerable<string> MetadataNames => Array.Empty<string>();

            public override bool TryGetMetadata(string metadataName, out object? metadata)
            {
                metadata = null;
                return false;
            }
        }

        private sealed class BothLease(TwoBudgetLimiter owner) : RateLimitLease
        {
            private int _disposed;

            public override bool IsAcquired => true;

            public override IEnumerable<string> MetadataNames => Array.Empty<string>();

            public override bool TryGetMetadata(string metadataName, out object? metadata)
            {
                metadata = null;
                return false;
            }

            protected override void Dispose(bool disposing)
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    // Báo hết idle ngay khi không còn lease nào giữ, để partition được dọn.
                    Interlocked.Decrement(ref owner._outstanding);
                }
            }
        }
    }
}
