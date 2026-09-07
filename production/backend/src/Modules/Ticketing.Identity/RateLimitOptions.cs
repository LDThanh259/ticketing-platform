namespace Ticketing.Identity;

/// <summary>
/// Chính sách rate limit / brute-force (Phase 10), section "Identity:RateLimit".
/// Tất cả cửa sổ là fixed window 1 phút. Áp dụng cho:
///   /auth/login, account mutations, /auth/callback, /api/v1/session/refresh, toàn bộ admin endpoints
///   (admin theo IP + theo actor sub).
/// </summary>
public sealed class RateLimitOptions
{
    /// <summary>GET /auth/login — số lần tối đa mỗi IP trong 1 phút.</summary>
    public int LoginLimitPerMinute { get; init; } = 60;

    /// <summary>Account register/resend/forgot/reset — số lần tối đa mỗi IP trong 1 phút.</summary>
    public int AccountLimitPerMinutePerIp { get; init; } = 30;

    /// <summary>Account register/resend/forgot/reset — số lần tối đa mỗi account hash trong 1 phút.</summary>
    public int AccountLimitPerMinutePerAccount { get; init; } = 10;

    /// <summary>Credential login/MFA verification — số lần tối đa mỗi account/challenge hash trong 1 phút.</summary>
    public int LoginLimitPerMinutePerAccount { get; init; } = 10;

    /// <summary>MFA setup/confirm/disable/recovery — số lần tối đa mỗi actor trong 1 phút.</summary>
    public int MfaLimitPerMinutePerActor { get; init; } = 10;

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
