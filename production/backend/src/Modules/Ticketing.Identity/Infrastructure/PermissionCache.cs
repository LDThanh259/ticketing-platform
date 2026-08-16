using System.Collections.Concurrent;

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
/// TTL (Identity:CacheTtlSeconds, mặc định 120s) là lưới an toàn cuối cùng cho các
/// nguồn thay đổi chưa nối invalidation (multi-instance, v.v.).
///
/// Session validity KHÔNG đi qua cache — luôn đọc DB (SessionStore).
/// </summary>
public sealed class TwoLayerPermissionCache : IPermissionCache
{
    private sealed record RoleSnapshotEntry(IReadOnlyList<string> Keys, DateTimeOffset CreatedAt);
    private sealed record UserSetEntry(
        UserPermissionSet Set,
        IReadOnlyList<(Guid RoleId, int Version)> RoleVersions,
        DateTimeOffset ExpiresAt);

    private readonly IRoleService _roles;
    private readonly IUserRoleService _userRoles;
    private readonly IUserPermissionService _userPermissions;
    private readonly TimeSpan _ttl;

    private readonly ConcurrentDictionary<(Guid RoleId, int Version), RoleSnapshotEntry> _roleSnapshots = new();
    private readonly ConcurrentDictionary<string, UserSetEntry> _userSets = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _buildLocks = new();
    private int _sweepCounter;

    public TwoLayerPermissionCache(
        IRoleService roles,
        IUserRoleService userRoles,
        IUserPermissionService userPermissions,
        IdentityOptions options)
    {
        _roles = roles;
        _userRoles = userRoles;
        _userPermissions = userPermissions;
        _ttl = TimeSpan.FromSeconds(Math.Max(15, options.CacheTtlSeconds));
    }

    public async Task<UserPermissionSet> GetUserPermissionSetAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        var key = KeyFor(userId, orgId);

        if (TryGetFreshEntry(key, out var entry)
            && await VersionsMatchAsync(entry.RoleVersions, userId, orgId, cancellationToken))
        {
            return entry.Set;
        }

        var buildLock = _buildLocks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await buildLock.WaitAsync(cancellationToken);
        try
        {
            if (TryGetFreshEntry(key, out var current)
                && await VersionsMatchAsync(current.RoleVersions, userId, orgId, cancellationToken))
            {
                return current.Set;
            }

            var built = await BuildAsync(userId, orgId, cancellationToken);
            _userSets[key] = new UserSetEntry(built.Set, built.RoleVersions, DateTimeOffset.UtcNow.Add(_ttl));
            SweepIfNeeded();
            return built.Set;
        }
        finally
        {
            buildLock.Release();
            TryReleaseBuildLock(key, buildLock);
        }
    }

    public void InvalidateUserAsync(Guid userId)
    {
        var prefix = $"permission-set:{userId:N}:";
        foreach (var key in _userSets.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                _userSets.TryRemove(key, out _);
            }
        }
    }

    private bool TryGetFreshEntry(string key, out UserSetEntry entry)
    {
        if (_userSets.TryGetValue(key, out var candidate) && candidate.ExpiresAt > DateTimeOffset.UtcNow)
        {
            entry = candidate;
            return true;
        }

        _userSets.TryRemove(key, out _);
        entry = null!;
        return false;
    }

    private async Task<bool> VersionsMatchAsync(IReadOnlyList<(Guid RoleId, int Version)> stored, Guid userId, Guid? orgId, CancellationToken cancellationToken)
    {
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

        return true;
    }

    private async Task<IReadOnlyList<(Guid RoleId, int Version)>> CurrentRoleVersionsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken)
    {
        var assignments = await _userRoles.ListForUserAsync(userId, cancellationToken);
        return assignments
            .Where(a => InMemoryRbacStore.SameScope(a.OrgId, orgId))
            .Select(a => (a.RoleId, a.PermissionVersion))
            .OrderBy(x => x.RoleId)
            .ToList();
    }

    private async Task<(UserPermissionSet Set, IReadOnlyList<(Guid RoleId, int Version)> RoleVersions)> BuildAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken)
    {
        var effects = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var versionMap = new Dictionary<Guid, int>();

        var assignments = await _userRoles.ListForUserAsync(userId, cancellationToken);
        foreach (var assignment in assignments)
        {
            if (!InMemoryRbacStore.SameScope(assignment.OrgId, orgId))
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

        return (set, versions);
    }

    private async Task<IReadOnlyList<string>> GetRoleKeysAsync(Guid roleId, int version, CancellationToken cancellationToken)
    {
        if (_roleSnapshots.TryGetValue((roleId, version), out var cached))
        {
            return cached.Keys;
        }

        var snapshot = await _roles.GetPermissionSnapshotAsync(roleId, cancellationToken);
        _roleSnapshots[(roleId, snapshot.PermissionVersion)] = new RoleSnapshotEntry(snapshot.PermissionKeys, DateTimeOffset.UtcNow);
        SweepIfNeeded();
        return snapshot.PermissionKeys;
    }

    private void TryReleaseBuildLock(string key, SemaphoreSlim buildLock)
    {
        if (buildLock.CurrentCount != 1 || _buildLocks.Count <= 256)
        {
            return;
        }

        _buildLocks.TryRemove(new KeyValuePair<string, SemaphoreSlim>(key, buildLock));
    }

    private void SweepIfNeeded()
    {
        var count = Interlocked.Increment(ref _sweepCounter);
        if (count < 256)
        {
            return;
        }

        Interlocked.Exchange(ref _sweepCounter, 0);
        var cutoff = DateTimeOffset.UtcNow - _ttl;

        foreach (var kv in _roleSnapshots)
        {
            if (kv.Value.CreatedAt < cutoff)
            {
                _roleSnapshots.TryRemove(kv.Key, out _);
            }
        }

        foreach (var kv in _userSets)
        {
            if (kv.Value.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                _userSets.TryRemove(kv.Key, out _);
            }
        }
    }

    private static string KeyFor(Guid userId, Guid? orgId) =>
        orgId is null
            ? $"permission-set:{userId:N}:global"
            : $"permission-set:{userId:N}:org:{orgId:N}";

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