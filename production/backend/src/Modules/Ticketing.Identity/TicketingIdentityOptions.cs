namespace Ticketing.Identity;

/// <summary>Identity module options, section "Identity".</summary>
public sealed class TicketingIdentityOptions
{
    /// <summary>
    /// TTL fallback (giây) cho permission cache lớp 2. Mặc định 120s (2 phút).
    /// user_roles/user_permissions đổi → invalidate ngay; role_permissions đổi →
    /// invalidate theo permission_version; TTL chỉ là lưới an toàn cuối cùng.
    /// </summary>
    public int CacheTtlSeconds { get; init; } = 120;

    /// <summary>
    /// Danh sách permission key được phép global-override org (ví dụ
    /// "identity.users.lock.global"): vẫn có hiệu lực khi request có orgId.
    /// Mặc định RỖNG — không có global admin bypass (Phase 0). Bật sau qua migration riêng.
    /// </summary>
    public string[] GlobalPermissionOverrides { get; init; } = [];

    /// <summary>Chính sách rate limit / brute-force (Phase 10), section "Identity:RateLimit".</summary>
    public RateLimitOptions RateLimit { get; init; } = new();

    /// <summary>Bắt buộc JWT hợp lệ (Phase 1). Không hỗ trợ false — guard chặn lúc startup.</summary>
    public bool RequireValidJwt { get; init; } = true;

    /// <summary>
    /// Cutover (Phase 11): chỉ có tác dụng nếu cutover_state chưa có record
    /// 'legacy_session_invalidation' — invalidate toàn bộ session legacy
    /// (auth_strength != 'oidc') đúng 1 lần, restart sau tự bỏ qua.
    /// </summary>
    public bool InvalidateLegacySessionsOnStartup { get; init; } = false;

    /// <summary>Email của bootstrap admin (Phase 11). Rỗng → bỏ qua.</summary>
    public string? BootstrapAdminEmail { get; init; }
}