using Microsoft.Extensions.Caching.Memory;
using Ticketing.Infrastructure.Caching;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Permission set của 1 user tại 1 scope (global hoặc org cụ thể).
/// Effects: role chỉ đóng góp "allow"; user_permissions đóng góp "allow" hoặc "deny".
/// </summary>
public sealed record UserPermissionSet(
    Guid UserId,
    Guid? OrgId,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Effects);

/// <summary>
/// Lớp 2 của permission cache. Key khái niệm: permission-set:{userId}:global và
/// permission-set:{userId}:org:{orgId}.
/// Interface giữ ổn định để AuthorizationDecisionService không phải đổi.
/// </summary>
public interface IPermissionCache
{
    Task<UserPermissionSet> GetUserPermissionSetAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Xóa trực tiếp cache lớp 2 của user (mọi scope) khi: user_roles/user_permissions đổi,
    /// organization_members.status đổi, user bị lock/ban/disable.
    /// </summary>
    void InvalidateUserAsync(Guid userId);

    void InvalidatePermissionAsync(string permissionKey);
}

/// <summary>
/// Cache 2 lớp (Step 7):
///
/// Lớp 1 — Role snapshot theo version: key (roleId, permission_version) → danh sách
/// permission keys. Khi role_permissions đổi, roles.permission_version tăng
/// (RoleService.Add/RemovePermission) nên key cũ tự lỗi thời, không cần xóa tay.
///
/// Lớp 2 — User permission set: key permission-set:{userId}:global /
/// permission-set:{userId}:org:{orgId}. Entry lưu kèm (roleId, version) của mọi role
/// đang giữ tại scope đó. Mỗi lần đọc, cache so sánh version hiện tại (lấy từ
/// IUserRoleService.ListForUserAsync) với version đã lưu: có thay đổi → miss → rebuild.
/// user_roles / user_permissions đổi → InvalidateUserAsync xóa entry trực tiếp.
/// Quyền trực tiếp cũng được đối chiếu với DB trên cache hit để invalidation thất bại
/// trong lúc Redis lỗi không giữ quyền cũ sau reconnect. TTL mặc định là 120s.
///
/// Session validity KHÔNG đi qua cache — luôn đọc DB (SessionStore).
/// </summary>
public sealed class TwoLayerPermissionCache : IPermissionCache
{
    private sealed record UserSetEntry(
        UserPermissionSet Set,
        IReadOnlyList<(Guid RoleId, int Version)> RoleVersions,
        IReadOnlyList<string> PermissionOverrides);

    private readonly IRoleService _roles;
    private readonly IUserRoleService _userRoles;
    private readonly IUserPermissionService _userPermissions;
    private readonly TimeSpan _ttl;
    private readonly ICacheStore _cacheStore;
    private readonly IKeyedLockProvider _lockProvider;

    public TwoLayerPermissionCache(
        IRoleService roles,
        IUserRoleService userRoles,
        IUserPermissionService userPermissions,
        TicketingIdentityOptions options)
        : this(roles, userRoles, userPermissions, options, null, null)
    {
    }

    public TwoLayerPermissionCache(
        IRoleService roles,
        IUserRoleService userRoles,
        IUserPermissionService userPermissions,
        TicketingIdentityOptions options,
        ICacheStore? cacheStore,
        IKeyedLockProvider? lockProvider)
    {
        _roles = roles;
        _userRoles = userRoles;
        _userPermissions = userPermissions;
        _ttl = TimeSpan.FromSeconds(Math.Max(15, options.CacheTtlSeconds));
        _lockProvider = lockProvider ?? new MemoryKeyedLockProvider();
        _cacheStore = cacheStore ?? new MemoryCacheStore(new MemoryCache(new MemoryCacheOptions()), _lockProvider);
    }

    public async Task<UserPermissionSet> GetUserPermissionSetAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        var key = KeyFor(userId, orgId);

        var cached = await _cacheStore.GetAsync<UserSetEntry>(key, cancellationToken);
        if (cached is not null && await VersionsMatchAsync(cached, userId, orgId, cancellationToken))
        {
            return cached.Set;
        }

        await using var lease = await _lockProvider.AcquireAsync(key, cancellationToken);

        var doubleChecked = await _cacheStore.GetAsync<UserSetEntry>(key, cancellationToken);
        if (doubleChecked is not null && await VersionsMatchAsync(doubleChecked, userId, orgId, cancellationToken))
        {
            return doubleChecked.Set;
        }

        var built = await BuildAsync(userId, orgId, cancellationToken);
        var entry = new UserSetEntry(built.Set, built.RoleVersions, built.PermissionOverrides);

        await _cacheStore.SetAsync(
            key,
            entry,
            new CacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = _ttl,
                Tags = new[] { TagForUser(userId) }
            },
            cancellationToken);

        return built.Set;
    }

    public void InvalidateUserAsync(Guid userId)
    {
        _cacheStore.RemoveByTagAsync(TagForUser(userId)).GetAwaiter().GetResult();
    }

    public void InvalidatePermissionAsync(string permissionKey)
    {
        _cacheStore.RemoveByTagAsync(TagForPermission(permissionKey)).GetAwaiter().GetResult();
    }

    private async Task<bool> VersionsMatchAsync(UserSetEntry entry, Guid userId, Guid? orgId, CancellationToken cancellationToken)
    {
        var stored = entry.RoleVersions;
        var current = await CurrentRoleVersionsAsync(userId, orgId, cancellationToken);
        if (stored.Count != current.Count)
        {
            return false;
        }

        for (var i = 0; i < stored.Count; i++)
        {
            if (stored[i] != current[i])
            {
                return false;
            }
        }

        // A failed Redis invalidation can leave old entries after recovery. Verify direct
        // grants/denies from the DB too; DB errors propagate and authorization fails closed.
        var overrides = await _userPermissions.ListAtScopeAsync(userId, orgId, cancellationToken);
        return entry.PermissionOverrides.SequenceEqual(OverrideKeys(overrides), StringComparer.Ordinal);
    }

    private async Task<IReadOnlyList<(Guid RoleId, int Version)>> CurrentRoleVersionsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken)
    {
        var assignments = await _userRoles.ListForUserAsync(userId, cancellationToken);
        return assignments
            .Where(a => InMemoryRbacStore.SameScope(a.OrgId, orgId)
                        && RbacGuard.IsRoleScopeCompatible(a.RoleScope, orgId))
            .Select(a => (a.RoleId, a.PermissionVersion))
            .OrderBy(x => x.RoleId)
            .ToList();
    }

    private async Task<(UserPermissionSet Set, IReadOnlyList<(Guid RoleId, int Version)> RoleVersions, IReadOnlyList<string> PermissionOverrides)> BuildAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken)
    {
        var effects = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var versionMap = new Dictionary<Guid, int>();

        var assignments = await _userRoles.ListForUserAsync(userId, cancellationToken);
        foreach (var assignment in assignments)
        {
            if (!InMemoryRbacStore.SameScope(assignment.OrgId, orgId)
                || !RbacGuard.IsRoleScopeCompatible(assignment.RoleScope, orgId))
            {
                continue;
            }

            var keys = await GetRoleKeysAsync(assignment.RoleId, assignment.PermissionVersion, cancellationToken);
            versionMap[assignment.RoleId] = assignment.PermissionVersion;
            foreach (var key in keys)
            {
                AddEffect(effects, key, "allow");
            }
        }

        var overrides = await _userPermissions.ListAtScopeAsync(userId, orgId, cancellationToken);
        foreach (var assignment in overrides)
        {
            AddEffect(effects, assignment.PermissionKey, assignment.Effect);
        }

        var set = new UserPermissionSet(
            userId,
            orgId,
            effects.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.OrderBy(e => e, StringComparer.Ordinal).ToList()));

        var versions = versionMap
            .OrderBy(kv => kv.Key)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();

        return (set, versions, OverrideKeys(overrides));
    }

    private static string[] OverrideKeys(IReadOnlyList<UserPermissionAssignment> overrides) => overrides
        .Select(a => a.PermissionKey + "\0" + a.Effect).OrderBy(key => key, StringComparer.Ordinal).ToArray();

    private async Task<IReadOnlyList<string>> GetRoleKeysAsync(Guid roleId, int version, CancellationToken cancellationToken)
    {
        var roleKey = $"role-snapshot:{roleId:N}:{version}";
        return await _cacheStore.GetOrCreateAsync(roleKey, async ct =>
        {
            var snapshot = await _roles.GetPermissionSnapshotAsync(roleId, ct);
            return (snapshot.PermissionKeys, new CacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = _ttl,
                Tags = snapshot.PermissionKeys.Select(TagForPermission).ToArray()
            });
        }, cancellationToken);
    }

    private static string KeyFor(Guid userId, Guid? orgId) =>
        orgId is null
            ? $"permission-set:{userId:N}:global"
            : $"permission-set:{userId:N}:org:{orgId:N}";

    private static string TagForUser(Guid userId) => $"user-permission-set:{userId:N}";
    private static string TagForPermission(string key) => $"permission-snapshot:{key}";

    private static void AddEffect(Dictionary<string, HashSet<string>> effects, string key, string effect)
    {
        if (!effects.TryGetValue(key, out var bucket))
        {
            bucket = new HashSet<string>(StringComparer.Ordinal);
            effects[key] = bucket;
        }

        bucket.Add(effect);
    }
}
