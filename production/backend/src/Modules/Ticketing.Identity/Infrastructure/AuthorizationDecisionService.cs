using Ticketing.Core.Abstractions;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Quyết định quyền theo permission (Phase 6). Tách rõ 2 bước:
///
/// Bước A — Gom permission có hiệu lực (chưa quyết định allow/deny):
///   1. session valid + user active được đảm bảo ở tầng trên (SessionService/middleware)
///   2. nếu request có orgId và user KHÔNG phải member active của org đó
///      → toàn bộ permission org-scoped của org đó bị loại
///   3. permission từ role global (user_roles.org_id = null) — qua PermissionCache lớp 2
///   4. nếu có orgId: + permission từ role org-scoped (user_roles.org_id = orgId)
///   5. + user_permissions global (org_id = null)
///   6. nếu có orgId: + user_permissions org-scoped (org_id = orgId)
///   → map {permission_key → danh sách effect từ mọi nguồn}
///
/// Bước B — Quyết định:
///   - có bất kỳ effect = deny → DENY (deny chỉ đến từ user_permissions.effect = deny;
///     role không có khái niệm deny — đây là override, không phải "role vs role")
///   - ngược lại có ít nhất 1 effect = allow → ALLOW
///   - không có entry nào → DENY (default-deny)
///
/// Quy tắc scope (Phase 0/7):
///   - Permission scope = both gán qua user_roles.org_id = null chỉ có hiệu lực khi
///     request KHÔNG có orgId; request có orgId cần assignment org-scoped riêng.
///   - Global permission chỉ pass khi request có orgId nếu key nằm trong
///     Identity:GlobalPermissionOverrides (mặc định rỗng — không có global admin bypass).
/// </summary>
public interface IAuthorizationDecisionService
{
    Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default);
}

public sealed class AuthorizationDecisionService : IAuthorizationDecisionService, IOrgPermissionEvaluator
{
    private readonly IPermissionCache _cache;
    private readonly IOrgAuthorizationService _orgAuthorization;
    private readonly IPermissionService? _permissions;
    private readonly IReadOnlySet<string> _globalOverrides;

    public AuthorizationDecisionService(IPermissionCache cache, IOrgAuthorizationService orgAuthorization, IPermissionService? permissions, TicketingIdentityOptions options)
    {
        _cache = cache;
        _orgAuthorization = orgAuthorization;
        _permissions = permissions;
        _globalOverrides = new HashSet<string>(options.GlobalPermissionOverrides, StringComparer.Ordinal);
    }

    // Compatibility for existing unit-test/fake compositions; production DI uses the DB-backed service above.
    public AuthorizationDecisionService(IPermissionCache cache, IOrgAuthorizationService orgAuthorization, TicketingIdentityOptions options)
        : this(cache, orgAuthorization, null, options) { }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        var merged = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        var globalSet = await _cache.GetUserPermissionSetAsync(userId, null, cancellationToken);
        AddEffects(merged, globalSet, orgId is null ? null : _globalOverrides);

        if (orgId is { } org)
        {
            if (await _orgAuthorization.IsActiveMemberAsync(userId, org, cancellationToken))
            {
                var orgSet = await _cache.GetUserPermissionSetAsync(userId, org, cancellationToken);
                AddEffects(merged, orgSet, null);
            }
        }

        return merged.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<string>)kv.Value.OrderBy(e => e, StringComparer.Ordinal).ToList());
    }

    public async Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)
    {
        var scope = _permissions is not null
            ? (await _permissions.GetByKeyAsync(permissionKey, cancellationToken))?.Scope
            : SeedCatalog.Permissions.FirstOrDefault(x => x.Key == permissionKey)?.Scope;
        if (scope is not ("global" or "organization" or "both")) return false;
        var isGlobal = scope == "global";
        var isOrganization = scope == "organization";
        if (isGlobal && orgId is not null && !_globalOverrides.Contains(permissionKey))
        {
            return false;
        }

        if (isOrganization && orgId is null)
        {
            return false;
        }

        if (scope == "both" && orgId is null)
        {
            // both-scope permissions are valid globally or at an organization scope.
        }

        var effects = await CollectPermissionEffectsAsync(userId, orgId, cancellationToken);
        if (!effects.TryGetValue(permissionKey, out var list))
        {
            return false;
        }

        return list.Contains("allow", StringComparer.Ordinal) && !list.Contains("deny", StringComparer.Ordinal);
    }

    // Contract trong shared kernel: cùng logic, khác ở chỗ chữ ký bắt buộc có tổ chức (orgId
    // không nullable) — đúng thứ ICurrentUserContext.HasPermission không diễn đạt được.
    Task<bool> IOrgPermissionEvaluator.HasPermissionAsync(
        Guid userId, string permissionKey, Guid organizationId, CancellationToken cancellationToken) =>
        HasPermissionAsync(userId, permissionKey, organizationId, cancellationToken);

    private static void AddEffects(Dictionary<string, HashSet<string>> merged, UserPermissionSet set, IReadOnlySet<string>? allowlist)
    {
        foreach (var (key, effects) in set.Effects)
        {
            if (allowlist is not null && !allowlist.Contains(key))
            {
                continue;
            }

            if (!merged.TryGetValue(key, out var bucket))
            {
                bucket = new HashSet<string>(StringComparer.Ordinal);
                merged[key] = bucket;
            }

            foreach (var effect in effects)
            {
                bucket.Add(effect);
            }
        }
    }
}
