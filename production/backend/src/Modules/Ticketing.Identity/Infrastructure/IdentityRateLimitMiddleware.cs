using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Rate limiting cho các endpoint nhạy cảm của Identity (Phase 10):
///   /auth/login, /auth/callback, /api/v1/session/refresh, toàn bộ admin endpoints.
/// Quy tắc:
///   - Fixed window 1 phút theo IP cho login/callback/refresh/admin.
///   - Admin còn có bucket riêng theo actor (claim sub) — độc lập với IP.
///   - Callback: đếm số lần exchange fail liên tiếp theo (IP, OIDC state);
///     vượt CallbackFailureThreshold → block tạm CallbackFailureBlock; thành công
///     (302) thì reset bộ đếm.
/// Lưu ý vận hành: bộ đếm nằm trong bộ nhớ của instance (mỗi pod một bộ đếm riêng).
/// Khi chạy sau reverse proxy, bật UseForwardedHeaders để RemoteIpAddress trỏ đúng client.
/// Chính sách password login tương lai (chưa kích hoạt): 5 fail/15 phút → lock
/// 15 phút; 10 fail → lock 1 giờ hoặc cần admin unlock; login thành công → reset
/// failed_login_count. Cột users.failed_login_count đã có sẵn; phần này nằm ở login
/// service khi bật password login, không nằm trong middleware này.
/// </summary>
public sealed class IdentityRateLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IdentityOptions _options;
    private readonly ILogger<IdentityRateLimitMiddleware> _logger;
    private readonly ConcurrentDictionary<string, FixedWindowCounter> _windows = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CallbackFailureState> _callbackFailures = new(StringComparer.Ordinal);
    private int _invocations;

    public IdentityRateLimitMiddleware(
        RequestDelegate next,
        IdentityOptions options,
        ILogger<IdentityRateLimitMiddleware> logger)
    {
        _next = next;
        _options = options;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isLogin = path.StartsWith("/auth/login", StringComparison.OrdinalIgnoreCase);
        var isCallback = path.StartsWith("/auth/callback", StringComparison.OrdinalIgnoreCase);
        var isRefresh = path.StartsWith("/api/v1/session/refresh", StringComparison.OrdinalIgnoreCase);
        var isAdmin = IsAdminPath(path);

        if (!isLogin && !isCallback && !isRefresh && !isAdmin)
        {
            await _next(context);
            return;
        }

        MaybePrune();

        var ip = ClientKey(context);

        // 1) Brute-force: block tạm khi callback exchange fail liên tiếp (IP + state).
        string? failKey = null;
        if (isCallback)
        {
            failKey = $"cb:{ip}:{CallbackStateKey(context)}";
            if (_callbackFailures.TryGetValue(failKey, out var failState)
                && failState.IsBlocked(DateTime.UtcNow))
            {
                await RejectAsync(context);
                return;
            }
        }

        // 2) Fixed-window rate limit theo IP / actor.
        if (isLogin && !TryConsume($"login:{ip}", _options.RateLimit.LoginLimitPerMinute))
        {
            await RejectAsync(context);
            return;
        }

        if (isCallback && !TryConsume($"callback:{ip}", _options.RateLimit.CallbackLimitPerMinute))
        {
            await RejectAsync(context);
            return;
        }

        if (isRefresh && !TryConsume($"refresh:{ip}", _options.RateLimit.RefreshLimitPerMinute))
        {
            await RejectAsync(context);
            return;
        }

        if (isAdmin)
        {
            if (!TryConsume($"admin-ip:{ip}", _options.RateLimit.AdminLimitPerMinutePerIp))
            {
                await RejectAsync(context);
                return;
            }

            var actor = context.User.FindFirst("sub")?.Value;
            if (!string.IsNullOrEmpty(actor)
                && !TryConsume($"admin-user:{actor}", _options.RateLimit.AdminLimitPerMinutePerUser))
            {
                await RejectAsync(context);
                return;
            }
        }

        await _next(context);

        // 3) Cập nhật bộ đếm failure cho callback sau khi biết kết quả exchange.
        if (failKey is not null)
        {
            RecordCallbackResult(failKey, context.Response.StatusCode);
        }
    }

    private bool TryConsume(string key, int limit)
    {
        if (limit <= 0)
        {
            return false; // 0/âm = cấm toàn bộ (cấu hình sai cũng an toàn).
        }

        var now = DateTime.UtcNow;
        return _windows.GetOrAdd(key, _ => new FixedWindowCounter()).TryConsume(limit, now);
    }

    private void RecordCallbackResult(string failKey, int statusCode)
    {
        var now = DateTime.UtcNow;
        var state = _callbackFailures.GetOrAdd(failKey, _ => new CallbackFailureState());
        state.Record(
            failed: statusCode >= 400,
            now,
            _options.RateLimit.CallbackFailureThreshold,
            _options.RateLimit.CallbackFailureBlock);
    }

    private async Task RejectAsync(HttpContext context)
    {
        _logger.LogWarning("Rate limit exceeded for {Path} from {Ip}", context.Request.Path, ClientKey(context));
        context.Response.Headers.RetryAfter = "60";
        await ApiProblem.WriteAsync(
            context,
            StatusCodes.Status429TooManyRequests,
            BusinessErrorCodes.RateLimited,
            "Too many requests. Please try again later.");
    }

    private void MaybePrune()
    {
        var n = Interlocked.Increment(ref _invocations);
        if ((n & 255) != 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var (key, counter) in _windows)
        {
            if (counter.IsExpired(now))
            {
                _windows.TryRemove(key, out _);
            }
        }

        foreach (var (key, state) in _callbackFailures)
        {
            if (state.IsExpired(now))
            {
                _callbackFailures.TryRemove(key, out _);
            }
        }
    }

    private static bool IsAdminPath(string path) =>
        path.StartsWith("/api/v1/identity", StringComparison.OrdinalIgnoreCase)
        || (path.StartsWith("/api/v1/orgs/", StringComparison.OrdinalIgnoreCase)
            && path.Contains("/members", StringComparison.OrdinalIgnoreCase));

    private static string ClientKey(HttpContext context)
    {
        if (context.Connection.RemoteIpAddress is { } remote)
        {
            return remote.ToString();
        }

        // TestServer / kết nối trực tiếp không có RemoteIpAddress: fallback X-Forwarded-For.
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            return forwarded.Split(',')[0].Trim();
        }

        return "unknown";
    }

    private static string CallbackStateKey(HttpContext context)
    {
        var state = context.Request.Query["state"].ToString();
        if (!string.IsNullOrEmpty(state))
        {
            return state;
        }

        return context.Request.Cookies.TryGetValue("oidc_login", out var cookie) ? cookie : "no-state";
    }

    private sealed class FixedWindowCounter
    {
        private readonly object _gate = new();
        private long _windowStartTicks;
        private int _count;
        private DateTime _lastUsedUtc = DateTime.UtcNow;

        public bool TryConsume(int limit, DateTime now)
        {
            lock (_gate)
            {
                _lastUsedUtc = now;
                var start = now.Ticks - (now.Ticks % TimeSpan.TicksPerMinute);
                if (start != _windowStartTicks)
                {
                    _windowStartTicks = start;
                    _count = 0;
                }

                if (_count >= limit)
                {
                    return false;
                }

                _count++;
                return true;
            }
        }

        public bool IsExpired(DateTime now)
        {
            lock (_gate)
            {
                return now - _lastUsedUtc >= TimeSpan.FromMinutes(2);
            }
        }
    }

    private sealed class CallbackFailureState
    {
        private readonly object _gate = new();
        private int _consecutiveFailures;
        private DateTime? _blockedUntilUtc;
        private DateTime _lastActivityUtc = DateTime.UtcNow;

        public bool IsBlocked(DateTime now)
        {
            lock (_gate)
            {
                return _blockedUntilUtc is { } until && until > now;
            }
        }

        public void Record(bool failed, DateTime now, int threshold, TimeSpan block)
        {
            lock (_gate)
            {
                _lastActivityUtc = now;
                if (_blockedUntilUtc is { } until)
                {
                    if (until > now)
                    {
                        return;
                    }

                    _blockedUntilUtc = null;
                    _consecutiveFailures = 0;
                }

                if (!failed)
                {
                    _consecutiveFailures = 0;
                    return;
                }

                _consecutiveFailures++;
                if (_consecutiveFailures >= threshold)
                {
                    _blockedUntilUtc = now.Add(block);
                }
            }
        }

        public bool IsExpired(DateTime now)
        {
            lock (_gate)
            {
                if (_blockedUntilUtc is { } until && until > now)
                {
                    return false;
                }

                return now - _lastActivityUtc >= TimeSpan.FromMinutes(2);
            }
        }
    }
}