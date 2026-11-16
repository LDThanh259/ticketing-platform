using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Caching;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.RateLimiting;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Rate limiting cho các endpoint nhạy cảm của Identity (Phase 10):
///   /auth/login, account mutations, /auth/callback, /api/v1/session/refresh, toàn bộ admin endpoints.
/// Quy tắc:
///   - Fixed window 1 phút theo IP cho login/account/callback/refresh/admin.
///   - Admin còn có bucket riêng theo actor (claim sub) — độc lập với IP.
///   - Callback: đếm số lần exchange fail liên tiếp theo (IP, OIDC state);
///     vượt CallbackFailureThreshold → block tạm CallbackFailureBlock; thành công
///     (302) thì reset bộ đếm.
/// </summary>
public sealed class IdentityRateLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly TicketingIdentityOptions _options;
    private readonly ILogger<IdentityRateLimitMiddleware> _logger;
    private readonly IFixedWindowRateLimiter _rateLimiter;
    private readonly ITemporaryBlockStore _blockStore;
    private readonly ConcurrentDictionary<string, int> _callbackFailures = new(StringComparer.Ordinal);

    public IdentityRateLimitMiddleware(
        RequestDelegate next,
        TicketingIdentityOptions options,
        ILogger<IdentityRateLimitMiddleware> logger)
        : this(next, options, logger, null, null)
    {
    }

    public IdentityRateLimitMiddleware(
        RequestDelegate next,
        TicketingIdentityOptions options,
        ILogger<IdentityRateLimitMiddleware> logger,
        IFixedWindowRateLimiter? rateLimiter,
        ITemporaryBlockStore? blockStore)
    {
        _next = next;
        _options = options;
        _logger = logger;
        var lockProvider = new MemoryKeyedLockProvider();
        _rateLimiter = rateLimiter ?? new MemoryFixedWindowRateLimiter(lockProvider);
        _blockStore = blockStore ?? new MemoryTemporaryBlockStore(lockProvider);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isLoginRedirect = path.StartsWith("/auth/login", StringComparison.OrdinalIgnoreCase);
        var accountKind = AccountKind(path);
        var isCallback = path.StartsWith("/auth/callback", StringComparison.OrdinalIgnoreCase);
        var isRefresh = path.StartsWith("/api/v1/session/refresh", StringComparison.OrdinalIgnoreCase);
        var isAdmin = IsAdminPath(path);

        if (!isLoginRedirect && accountKind is null && !isCallback && !isRefresh && !isAdmin)
        {
            await _next(context);
            return;
        }

        var ip = ClientKey(context);
        var window = TimeSpan.FromMinutes(1);
        var actor = context.User.FindFirst("sub")?.Value;

        // 1) Brute-force: block tạm khi callback exchange fail liên tiếp (IP + state).
        string? failKey = null;
        if (isCallback)
        {
            failKey = $"cb:{ip}:{CallbackStateKey(context)}";
            if (await _blockStore.IsBlockedAsync(failKey))
            {
                await RejectAsync(context);
                return;
            }
        }

        // 2) Fixed-window rate limit theo IP / actor.
        if (isLoginRedirect && !(await ConsumeAsync($"login:{ip}", _options.RateLimit.LoginLimitPerMinute, window)))
        {
            await RejectAsync(context);
            return;
        }

        if (accountKind is not null && !(await ConsumeAsync($"account-ip:{accountKind}:{ip}", AccountIpLimit(accountKind), window)))
        {
            await RejectAsync(context);
            return;
        }

        if (accountKind is not null)
        {
            var subject = await AccountSubjectKeyAsync(context, accountKind, actor);
            if (!string.IsNullOrEmpty(subject)
                && !(await ConsumeAsync($"account-subject:{accountKind}:{subject}", AccountSubjectLimit(accountKind), window)))
            {
                await RejectAsync(context);
                return;
            }
        }

        if (isCallback && !(await ConsumeAsync($"callback:{ip}", _options.RateLimit.CallbackLimitPerMinute, window)))
        {
            await RejectAsync(context);
            return;
        }

        if (isRefresh && !(await ConsumeAsync($"refresh:{ip}", _options.RateLimit.RefreshLimitPerMinute, window)))
        {
            await RejectAsync(context);
            return;
        }

        if (isAdmin)
        {
            if (!(await ConsumeAsync($"admin-ip:{ip}", _options.RateLimit.AdminLimitPerMinutePerIp, window)))
            {
                await RejectAsync(context);
                return;
            }

            if (!string.IsNullOrEmpty(actor)
                && !(await ConsumeAsync($"admin-user:{actor}", _options.RateLimit.AdminLimitPerMinutePerUser, window)))
            {
                await RejectAsync(context);
                return;
            }
        }

        await _next(context);

        // 3) Cập nhật bộ đếm failure cho callback sau khi biết kết quả exchange.
        if (failKey is not null)
        {
            await RecordCallbackResultAsync(failKey, context.Response.StatusCode);
        }
    }

    private async ValueTask<bool> ConsumeAsync(string key, int limit, TimeSpan window)
    {
        if (limit <= 0)
        {
            return false;
        }

        var result = await _rateLimiter.ConsumeAsync(key, limit, window);
        return result.Allowed;
    }

    private async Task RecordCallbackResultAsync(string failKey, int statusCode)
    {
        if (statusCode >= 400)
        {
            var count = _callbackFailures.AddOrUpdate(failKey, 1, (_, current) => current + 1);
            if (count >= _options.RateLimit.CallbackFailureThreshold)
            {
                await _blockStore.BlockAsync(failKey, _options.RateLimit.CallbackFailureBlock);
                _callbackFailures.TryRemove(failKey, out _);
            }
        }
        else
        {
            _callbackFailures.TryRemove(failKey, out _);
            await _blockStore.ResetAsync(failKey);
        }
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

    private static bool IsAdminPath(string path) =>
        path.StartsWith("/api/v1/identity", StringComparison.OrdinalIgnoreCase)
        || (path.StartsWith("/api/v1/orgs/", StringComparison.OrdinalIgnoreCase)
            && path.Contains("/members", StringComparison.OrdinalIgnoreCase));

    private static string? AccountKind(string path)
    {
        if (!path.StartsWith("/api/v1/account/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var tail = path["/api/v1/account/".Length..].TrimEnd('/').ToLowerInvariant();
        if (tail == "mfa/status")
        {
            return null;
        }

        if (tail is "login" or "login/mfa")
        {
            return "login";
        }

        if (tail.StartsWith("mfa/", StringComparison.Ordinal))
        {
            return "mfa";
        }

        if (tail == "change-password")
        {
            return "password";
        }

        return tail is "register" or "resend-confirmation" or "forgot-password" or "reset-password"
            ? "account"
            : null;
    }

    private int AccountIpLimit(string kind) => kind switch
    {
        "login" => _options.RateLimit.LoginLimitPerMinute,
        "mfa" => _options.RateLimit.AccountLimitPerMinutePerIp,
        _ => _options.RateLimit.AccountLimitPerMinutePerIp
    };

    private int AccountSubjectLimit(string kind) => kind switch
    {
        "login" => _options.RateLimit.LoginLimitPerMinutePerAccount,
        "mfa" => _options.RateLimit.MfaLimitPerMinutePerActor,
        _ => _options.RateLimit.AccountLimitPerMinutePerAccount
    };

    private static async Task<string?> AccountSubjectKeyAsync(HttpContext context, string kind, string? actor)
    {
        if ((kind is "mfa" or "password") && !string.IsNullOrWhiteSpace(actor))
        {
            return Hash(actor);
        }

        context.Request.EnableBuffering();
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        context.Request.Body.Position = 0;
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var value = kind == "login" && root.TryGetProperty("challengeId", out var challenge)
                ? challenge.GetString()
                : root.TryGetProperty("email", out var email)
                    ? email.GetString()
                    : root.TryGetProperty("userId", out var userId)
                        ? userId.GetString()
                        : null;
            return string.IsNullOrWhiteSpace(value) ? null : Hash(value.Trim().ToLowerInvariant());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..24];

    private static string ClientKey(HttpContext context)
    {
        if (context.Connection.RemoteIpAddress is { } remote)
        {
            return remote.ToString();
        }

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
}
