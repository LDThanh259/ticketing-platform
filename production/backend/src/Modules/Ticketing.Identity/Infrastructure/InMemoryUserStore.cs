using System.Collections.Concurrent;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Shared in-memory backing store for user lifecycle services (provisioning,
/// status, and admin) so tests exercise the same cross-service semantics as
/// Postgres without a database. Every created/imported user is also recorded in
/// InMemoryRbacStore.KnownUsers so role/permission assignment guards see them.
/// </summary>
public sealed class InMemoryUserStore
{
    public sealed record UserRow(
        Guid Id,
        string? ExternalSubject,
        string? Email,
        string? DisplayName,
        string Status,
        DateTime? LockedUntil,
        string? LockReason,
        string? BanReason,
        int FailedLoginCount,
        DateTime? LastLoginAt,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        int RowVersion,
        bool EmailConfirmed = false);

    private readonly InMemoryRbacStore _rbac;
    internal InMemoryRbacStore RbacStore => _rbac;

    public ConcurrentDictionary<Guid, UserRow> Users { get; } = new();
    public ConcurrentDictionary<string, Guid> UsersBySubject { get; } = new();

    /// <summary>
    /// Mật khẩu dạng thử nghiệm trong bộ nhớ của tiến trình dev/test, dùng chung
    /// giữa luồng đăng ký và admin-create để user tạo ở màn quản trị có thể đăng
    /// nhập ở nhánh InMemory. Không bao giờ serialize trường này ra API.
    /// </summary>
    public ConcurrentDictionary<Guid, string> Passwords { get; } = new();

    public InMemoryUserStore(InMemoryRbacStore rbac) => _rbac = rbac;

    public UserRow? Get(Guid userId) => Users.TryGetValue(userId, out var row) ? row : null;

    /// <summary>
    /// Seeds (or overwrites) a user row, keeping KnownUsers and UsersBySubject in
    /// sync. Used by tests and by InMemoryUserStatusService for expired-lock resets.
    /// </summary>
    public UserRow Seed(
        Guid userId,
        string status = "active",
        DateTime? lockedUntil = null,
        string? externalSubject = null,
        string? email = null,
        string? displayName = null,
        string? banReason = null,
        bool? emailConfirmed = null)
    {
        var now = DateTime.UtcNow;
        var existing = Users.TryGetValue(userId, out var current) ? current : null;
        var row = new UserRow(
            userId,
            externalSubject ?? existing?.ExternalSubject,
            email ?? existing?.Email,
            displayName ?? existing?.DisplayName,
            status,
            lockedUntil ?? existing?.LockedUntil,
            existing?.LockReason,
            banReason ?? existing?.BanReason,
            existing?.FailedLoginCount ?? 0,
            existing?.LastLoginAt,
            existing?.CreatedAt ?? now,
            now,
            (existing?.RowVersion ?? 0) + 1,
            emailConfirmed ?? existing?.EmailConfirmed ?? false);

        Users[userId] = row;
        _rbac.KnownUsers.TryAdd(userId, 0);
        if (row.ExternalSubject is not null)
        {
            UsersBySubject[row.ExternalSubject] = userId;
        }

        return row;
    }

    /// <summary>
    /// Finds an existing user by external subject or creates one with status
    /// active — mirrors PostgresUserProvisioningService upsert semantics.
    /// </summary>
    public UserRow FindOrCreate(string externalSubject, string? email = null, string? displayName = null)
    {
        if (UsersBySubject.TryGetValue(externalSubject, out var existingId))
        {
            if (!Users.TryGetValue(existingId, out var existing))
            {
                existing = CreateRow(existingId, externalSubject, email, displayName, "active");
                Users[existingId] = existing;
                _rbac.KnownUsers.TryAdd(existingId, 0);
            }

            return existing;
        }

        var id = Guid.TryParse(externalSubject, out var parsedId) ? parsedId : Guid.NewGuid();
        if (Users.TryGetValue(id, out var existingById))
        {
            UsersBySubject[externalSubject] = id;
            return existingById;
        }

        var row = CreateRow(id, externalSubject, email, displayName, "active");
        Users[id] = row;
        UsersBySubject[externalSubject] = id;
        _rbac.KnownUsers.TryAdd(id, 0);
        return row;
    }

    /// <summary>
    /// Applies a mutation to a user row, bumping RowVersion and UpdatedAt. Throws
    /// NotFoundException when the user does not exist.
    /// </summary>
    public UserRow Update(Guid userId, Func<UserRow, UserRow> mutate)
    {
        if (!Users.TryGetValue(userId, out var current))
        {
            throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        }

        var updated = mutate(current) with { RowVersion = current.RowVersion + 1, UpdatedAt = DateTime.UtcNow };
        Users[userId] = updated;
        return updated;
    }

    private static UserRow CreateRow(Guid id, string? externalSubject, string? email, string? displayName, string status)
    {
        var now = DateTime.UtcNow;
        return new UserRow(id, externalSubject, email, displayName, status, null, null, null, 0, null, now, now, 1);
    }
}
