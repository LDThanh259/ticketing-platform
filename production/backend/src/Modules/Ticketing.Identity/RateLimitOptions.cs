namespace Ticketing.Identity;

/// <summary>
/// Chính sách rate limit / brute-force (Phase 10), section "Identity:RateLimit".
/// Tất cả cửa sổ là fixed window 1 phút. Áp dụng cho:
///   /auth/login, /auth/callback, /api/v1/session/refresh, toàn bộ admin endpoints
///   (admin theo IP + theo actor sub).
/// </summary>
public sealed class RateLimitOptions
{
    /// <summary>GET /auth/login — số lần tối đa mỗi IP trong 1 phút.</summary>
    public int LoginLimitPerMinute { get; init; } = 60;

    /// <summary>GET /auth/callback — số lần tối đa mỗi IP trong 1 phút.</summary>
    public int CallbackLimitPerMinute { get; init; } = 30;

    /// <summary>
    /// Số lần exchange fail liên tiếp (cùng IP + OIDC state) trước khi block tạm.
    /// </summary>
    public int CallbackFailureThreshold { get; init; } = 5;

    /// <summary>Thời gian block tạm sau khi vượt CallbackFailureThreshold.</summary>
    public TimeSpan CallbackFailureBlock { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>POST /api/v1/session/refresh — số lần tối đa mỗi IP trong 1 phút.</summary>
    public int RefreshLimitPerMinute { get; init; } = 120;

    /// <summary>Admin endpoints — số lần tối đa mỗi IP trong 1 phút.</summary>
    public int AdminLimitPerMinutePerIp { get; init; } = 300;

    /// <summary>Admin endpoints — số lần tối đa mỗi actor (sub) trong 1 phút.</summary>
    public int AdminLimitPerMinutePerUser { get; init; } = 120;
}