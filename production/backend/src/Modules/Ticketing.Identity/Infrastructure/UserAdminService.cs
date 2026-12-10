using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Admin user lifecycle management: read/list, update profile, and the
/// status transitions lock/unlock/ban/unban/disable/enable plus session
/// revocation. Every mutation bumps the user RowVersion; profile updates are
/// concurrency-checked (409 when the expected row version is stale).
/// Ban/disable/lock revoke sessions and invalidate the permission cache so the
/// change is effective immediately.
/// Audit: mọi mutation ghi audit_logs ĐỒNG BỘ — với Postgres trong cùng
/// transaction với UPDATE, đảm bảo commit thành công thì log không bị mất.
/// </summary>
public interface IUserAdminService
{
    Task<UserDto> CreateByAdminAsync(string email, string password, string? displayName, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<UserSearchResult> SearchAsync(string query, string status, string sort, bool descending, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<UserDto> UpdateAsync(Guid id, UserUpdateRequest request, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> LockAsync(Guid id, TimeSpan duration, string? reason, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> UnlockAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> BanAsync(Guid id, string? reason, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> UnbanAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> DisableAsync(Guid id, string? reason, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> EnableAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> ConfirmEmailManuallyAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<UserDto> RevokeSessionsAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default);
}

/// <summary>In-memory admin service backed by the shared InMemoryUserStore.</summary>
public sealed class InMemoryUserAdminService : IUserAdminService
{
    private readonly InMemoryUserStore _store;
    private readonly ISessionStore _sessions;
    private readonly Lazy<IPermissionCache>? _cache;
    private readonly IAuditLogService? _audit;
    private readonly IOutboxRepository? _outbox;

    public InMemoryUserAdminService(
        InMemoryUserStore store,
        ISessionStore sessions,
        Lazy<IPermissionCache>? cache = null,
        IAuditLogService? audit = null,
        IOutboxRepository? outbox = null)
    {
        _store = store;
        _sessions = sessions;
        _cache = cache;
        _audit = audit;
        _outbox = outbox;
    }

    public async Task<UserDto> CreateByAdminAsync(
        string email,
        string password,
        string? displayName,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (!IsValidEmail(normalizedEmail) || !IsStrongEnough(password))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Email or password is invalid.");
        }

        InMemoryUserStore.UserRow created;
        lock (_store)
        {
            if (_store.Users.Values.Any(u => string.Equals(u.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConflictException(BusinessErrorCodes.Conflict, "A user with this email already exists.");
            }

            created = _store.Seed(
                Guid.NewGuid(),
                status: "pending",
                externalSubject: normalizedEmail,
                email: normalizedEmail,
                displayName: DisplayName(normalizedEmail, displayName),
                emailConfirmed: false);
            _store.Passwords[created.Id] = password;
        }

        if (_audit is not null)
        {
            await _audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.create", created.Id), cancellationToken);
        }

        return ToDto(created);
    }

    public Task<UserDto?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.Get(id) is { } row ? ToDto(row) : null);

    public Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var list = _store.Users.Values
            .OrderBy(u => u.CreatedAt)
            .Select(ToDto)
            .ToList();
        return Task.FromResult<IReadOnlyList<UserDto>>(list);
    }

    public Task<UserSearchResult> SearchAsync(string query, string status, string sort, bool descending, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var users = _store.Users.Values.ToArray();
        var matches = users.Where(u =>
            (status.Length == 0 || u.Status == status) &&
            (query.Length == 0 ||
             u.DisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
             u.Email?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)).ToArray();

        var ordered = sort switch
        {
            "name" => OrderBy(u => u.DisplayName ?? u.Email ?? "", StringComparer.OrdinalIgnoreCase),
            "failed" => OrderBy(u => u.FailedLoginCount),
            "lastLogin" => OrderBy(u => u.LastLoginAt ?? DateTime.MinValue),
            _ => OrderBy(u => u.CreatedAt),
        };
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(matches.Length / (double)pageSize)));
        var items = ordered.ThenBy(u => u.Id).Skip((page - 1) * pageSize).Take(pageSize).Select(ToDto).ToArray();
        return Task.FromResult(new UserSearchResult(items, matches.Length, page, users.Length,
            users.Count(u => u.Status == "active"), users.Count(u => u.Status == "locked"), users.Count(u => u.Status == "banned")));

        IOrderedEnumerable<InMemoryUserStore.UserRow> OrderBy<T>(
            Func<InMemoryUserStore.UserRow, T> key, IComparer<T>? comparer = null) =>
            descending ? matches.OrderByDescending(key, comparer) : matches.OrderBy(key, comparer);
    }

    public Task<UserDto> UpdateAsync(Guid id, UserUpdateRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var row = RequireUser(id);
        if (row.RowVersion != request.ExpectedRowVersion)
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "User was modified by another request.");
        }

        var updated = _store.Update(id, current => current with
        {
            DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? current.DisplayName : request.DisplayName.Trim(),
            Email = string.IsNullOrWhiteSpace(request.Email) ? current.Email : request.Email.Trim().ToLowerInvariant()
        });
        _audit?.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.update", id), cancellationToken);
        return Task.FromResult(ToDto(updated));
    }

    public async Task<UserDto> LockAsync(Guid id, TimeSpan duration, string? reason, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        GuardSelfMutation(actorUserId, id, "lock");
        InMemoryUserStore.UserRow updated;
        lock (_store.RbacStore)
        {
            var row = RequireUser(id);
            if (row.Status is "banned" or "disabled")
            {
                throw new ConflictException(BusinessErrorCodes.Conflict, "Cannot lock a user that is banned or disabled.");
            }

            OrganizationOwnerGuard.EnsureUserCanBeDeactivated(_store.RbacStore, _store, id);
            updated = _store.Update(id, current => current with
            {
                Status = "locked",
                LockedUntil = DateTime.UtcNow.Add(duration),
                LockReason = string.IsNullOrWhiteSpace(reason) ? null : reason
            });
        }
        _cache?.Value.InvalidateUserAsync(id);
        _audit?.WriteAsync(
            AuditLogEntry.ForUser(actorUserId, "user.lock", id,
                AuditLog.Metadata(("durationMinutes", (int)duration.TotalMinutes), ("reason", reason))),
            cancellationToken);
        await _sessions.RevokeAllForUserAsync(id, cancellationToken);
        return ToDto(updated);
    }

    public Task<UserDto> UnlockAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var row = RequireUser(id);
        if (row.Status is "banned" or "disabled")
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Cannot unlock a user that is banned or disabled.");
        }

        if (row.Status == "active")
        {
            return Task.FromResult(ToDto(row));
        }

        var updated = _store.Update(id, current => current with { Status = "active", LockedUntil = null, LockReason = null });
        _cache?.Value.InvalidateUserAsync(id);
        _audit?.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.unlock", id), cancellationToken);
        return Task.FromResult(ToDto(updated));
    }

    public async Task<UserDto> BanAsync(Guid id, string? reason, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        GuardSelfMutation(actorUserId, id, "ban");
        InMemoryUserStore.UserRow updated;
        lock (_store.RbacStore)
        {
            RequireUser(id);
            OrganizationOwnerGuard.EnsureUserCanBeDeactivated(_store.RbacStore, _store, id);
            updated = _store.Update(id, current => current with
            {
                Status = "banned",
                BanReason = string.IsNullOrWhiteSpace(reason) ? null : reason,
                LockedUntil = null,
                LockReason = null
            });
        }
        await _sessions.RevokeAllForUserAsync(id, cancellationToken);
        _cache?.Value.InvalidateUserAsync(id);
        _audit?.WriteAsync(
            AuditLogEntry.ForUser(actorUserId, "user.ban", id, AuditLog.Metadata(("reason", reason))),
            cancellationToken);
        return ToDto(updated);
    }

    public Task<UserDto> UnbanAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var row = RequireUser(id);
        if (row.Status != "banned")
        {
            return Task.FromResult(ToDto(row));
        }

        var updated = _store.Update(id, current => current with { Status = "active", BanReason = null });
        _cache?.Value.InvalidateUserAsync(id);
        _audit?.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.unban", id), cancellationToken);
        return Task.FromResult(ToDto(updated));
    }

    public async Task<UserDto> DisableAsync(Guid id, string? reason, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        GuardSelfMutation(actorUserId, id, "disable");
        InMemoryUserStore.UserRow updated;
        lock (_store.RbacStore)
        {
            RequireUser(id);
            OrganizationOwnerGuard.EnsureUserCanBeDeactivated(_store.RbacStore, _store, id);
            updated = _store.Update(id, current => current with
            {
                Status = "disabled",
                LockedUntil = null,
                LockReason = null
            });
        }
        await _sessions.RevokeAllForUserAsync(id, cancellationToken);
        _cache?.Value.InvalidateUserAsync(id);
        _audit?.WriteAsync(
            AuditLogEntry.ForUser(actorUserId, "user.disable", id, AuditLog.Metadata(("reason", reason))),
            cancellationToken);
        return ToDto(updated);
    }

    public Task<UserDto> EnableAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var row = RequireUser(id);
        if (row.Status == "active")
        {
            return Task.FromResult(ToDto(row));
        }

        if (row.Status == "banned")
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Cannot enable a banned user; unban them first.");
        }

        var updated = _store.Update(id, current => current with { Status = "active", LockedUntil = null, LockReason = null });
        _cache?.Value.InvalidateUserAsync(id);
        _audit?.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.enable", id), cancellationToken);
        return Task.FromResult(ToDto(updated));
    }

    public async Task<UserDto> ConfirmEmailManuallyAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var row = RequireUser(id);
        if (row.EmailConfirmed)
        {
            return ToDto(row);
        }

        if (row.Status == "banned")
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Cannot confirm a banned user; unban them first.");
        }

        var updated = _store.Update(id, current => current with
        {
            EmailConfirmed = true,
            Status = current.Status is "disabled" or "locked" or "pending" ? "active" : current.Status,
            LockedUntil = current.Status is "disabled" or "locked" or "pending" ? null : current.LockedUntil,
            LockReason = current.Status is "disabled" or "locked" or "pending" ? null : current.LockReason
        });
        _cache?.Value.InvalidateUserAsync(id);
        if (_outbox is not null && !string.IsNullOrWhiteSpace(updated.Email))
        {
            await _outbox.WriteAsync(
                "identity.user",
                updated.Id.ToString("D"),
                IdentityEventTypes.AccountActivatedManually,
                new
                {
                    userId = updated.Id,
                    email = updated.Email,
                    displayName = updated.DisplayName
                },
                cancellationToken);
        }

        if (_audit is not null)
        {
            await _audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.confirm_email", id), cancellationToken);
        }

        return ToDto(updated);
    }

    public async Task<UserDto> RevokeSessionsAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        RequireUser(id);
        await _sessions.RevokeAllForUserAsync(id, cancellationToken);
        _audit?.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.revoke_sessions", id), cancellationToken);
        return ToDto(_store.Get(id)!);
    }

    private InMemoryUserStore.UserRow RequireUser(Guid id) =>
        _store.Get(id) ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);

    private static void GuardSelfMutation(Guid actor, Guid target, string action)
    {
        if (actor == target)
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, $"You cannot {action} your own account.");
        }
    }

    private static UserDto ToDto(InMemoryUserStore.UserRow row) => new(
        row.Id, row.ExternalSubject, row.Email, row.DisplayName,
        row.Status, row.LockedUntil, row.LockReason, row.BanReason,
        row.FailedLoginCount, row.LastLoginAt, row.CreatedAt, row.UpdatedAt, row.RowVersion,
        row.EmailConfirmed);

    internal static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 320 || email.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = email.IndexOf('@');
        return at > 0 && at == email.LastIndexOf('@') && at < email.Length - 1 && email[(at + 1)..].Contains('.');
    }

    internal static bool IsStrongEnough(string? password) =>
        !string.IsNullOrEmpty(password)
        && password.Length >= 8
        && password.Any(char.IsDigit)
        && password.Any(c => !char.IsLetterOrDigit(c));

    internal static string DisplayName(string email, string? displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName))
        {
            return displayName.Trim();
        }

        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }
}

/// <summary>
/// Postgres admin service backed by the users table. Mỗi mutation chạy trong
/// transaction: UPDATE + INSERT audit_logs rồi COMMIT, nên audit đồng bộ và
/// không thể rơi rụng khi commit thành công.
/// </summary>
public sealed class PostgresUserAdminService(
    IConfiguration configuration,
    ISessionStore sessions,
    Lazy<IPermissionCache>? cache = null,
    IAuditLogService? audit = null,
    UserManager<ApplicationUser>? users = null,
    AuthDbContext? db = null,
    IOutboxRepository? outbox = null) : IUserAdminService
{
    private const string SelectSql =
        """
        SELECT id, external_subject, email, display_name, status, lockout_end AS locked_until,
               lock_reason, ban_reason, access_failed_count AS failed_login_count, last_login_at,
               created_at, updated_at, row_version, email_confirmed
        FROM identity.users
        """;

    private const string SearchFilter = """
        (@status = '' OR status = @status)
        AND (@query = '' OR strpos(lower(coalesce(display_name, '')), lower(@query)) > 0
                         OR strpos(lower(coalesce(email, '')), lower(@query)) > 0)
        """;

    /// <summary>
    /// Tạo người dùng mới từ màn quản trị. Khác luồng đăng ký công khai ở chỗ lỗi
    /// trùng email/password yếu được trả rõ cho admin (đã có quyền xem danh sách),
    /// thay vì accepted-result chống dò tài khoản. User vẫn ở trạng thái pending,
    /// chưa xác thực email, được gán customer role nếu có và nhận email xác thực
    /// qua outbox trong cùng transaction.
    /// </summary>
    public async Task<UserDto> CreateByAdminAsync(
        string email,
        string password,
        string? displayName,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (users is null || db is null || outbox is null)
        {
            throw new InvalidOperationException("PostgresUserAdminService is missing its create-user dependencies.");
        }

        var normalizedEmailInput = (email ?? string.Empty).Trim();
        var normalizedEmail = users.NormalizeEmail(normalizedEmailInput);
        if (!InMemoryUserAdminService.IsValidEmail(normalizedEmailInput)
            || !InMemoryUserAdminService.IsStrongEnough(password))
        {
            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                "Email or password is invalid. Password must be at least 8 characters and include a digit and a symbol.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using (var guard = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@normalized_email, 0));",
            connection,
            (NpgsqlTransaction)transaction.GetDbTransaction()))
        {
            guard.Parameters.AddWithValue("normalized_email", normalizedEmail);
            await guard.ExecuteNonQueryAsync(cancellationToken);
        }

        if (await users.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A user with this email already exists.");
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = normalizedEmailInput,
            NormalizedUserName = users.NormalizeName(normalizedEmailInput),
            Email = normalizedEmailInput,
            NormalizedEmail = normalizedEmail,
            EmailConfirmed = false,
            LockoutEnabled = true,
            PasswordResetRequired = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConflictException(BusinessErrorCodes.Conflict, "A user with this email already exists.");
            }

            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        var resolvedDisplayName = InMemoryUserAdminService.DisplayName(normalizedEmailInput, displayName);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO identity.users (id, user_name, normalized_user_name, email, normalized_email, external_subject, display_name, status, created_at, updated_at)
            VALUES ({user.Id}, {normalizedEmailInput.ToLowerInvariant()}, {normalizedEmail}, {normalizedEmailInput.ToLowerInvariant()}, {normalizedEmail}, {user.Id.ToString()}, {resolvedDisplayName}, 'pending', now(), now())
            ON CONFLICT (id) DO UPDATE SET
                display_name = EXCLUDED.display_name,
                status = EXCLUDED.status,
                external_subject = EXCLUDED.external_subject,
                updated_at = now();
            """,
            cancellationToken);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO identity.user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
            SELECT gen_random_uuid(), {user.Id}, r.id, NULL, NULL, now(), 1
            FROM identity.roles r
            WHERE r.name = 'customer' AND r.scope = 'global'
            ON CONFLICT DO NOTHING;
            """,
            cancellationToken);

        await EnqueueConfirmationAsync(user, transaction, cancellationToken);

        if (audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(actorUserId, "user.create", user.Id),
                connection,
                (NpgsqlTransaction)transaction.GetDbTransaction(),
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (await GetAsync(user.Id, cancellationToken))!;
    }

    private async Task EnqueueConfirmationAsync(ApplicationUser user, IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        var token = await users!.GenerateEmailConfirmationTokenAsync(user);
        var payload = new
        {
            userId = user.Id,
            email = user.Email,
            token,
            purpose = "email_confirmation"
        };

        await outbox!.WriteAsync(
            "identity.user",
            user.Id.ToString("D"),
            "identity.email_confirmation_requested",
            payload,
            (NpgsqlConnection)db!.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction(),
            cancellationToken);

        var profilePayload = new
        {
            userId = user.Id,
            email = user.Email,
            phoneNumber = user.PhoneNumber,
            username = user.UserName
        };

        await outbox.WriteAsync(
            "identity.user",
            user.Id.ToString("D"),
            AccountService.UserProfileChangedEventType,
            profilePayload,
            (NpgsqlConnection)db.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction(),
            cancellationToken);
    }

    public async Task<UserSearchResult> SearchAsync(string query, string status, string sort, bool descending, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var column = sort switch
        {
            "name" => "lower(coalesce(display_name, email, ''))",
            "failed" => "access_failed_count",
            "lastLogin" => "coalesce(last_login_at, '-infinity')",
            _ => "created_at",
        };
        var direction = descending ? "DESC" : "ASC";
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        await using var counts = new NpgsqlCommand($"""
            SELECT count(*), count(*) FILTER (WHERE status = 'active'),
                   count(*) FILTER (WHERE status = 'locked'), count(*) FILTER (WHERE status = 'banned'),
                   count(*) FILTER (WHERE {SearchFilter})
            FROM identity.users;
            """, connection, transaction);
        counts.Parameters.AddWithValue("query", query);
        counts.Parameters.AddWithValue("status", status);
        int total, active, locked, banned, matched;
        await using (var reader = await counts.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            total = checked((int)reader.GetInt64(0));
            active = checked((int)reader.GetInt64(1));
            locked = checked((int)reader.GetInt64(2));
            banned = checked((int)reader.GetInt64(3));
            matched = checked((int)reader.GetInt64(4));
        }

        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(matched / (double)pageSize)));
        await using var rows = new NpgsqlCommand(
            $"{SelectSql} WHERE {SearchFilter} ORDER BY {column} {direction}, id LIMIT @size OFFSET @offset;",
            connection, transaction);
        rows.Parameters.AddWithValue("query", query);
        rows.Parameters.AddWithValue("status", status);
        rows.Parameters.AddWithValue("size", pageSize);
        rows.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        var users = new List<UserDto>();
        await using (var reader = await rows.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                users.Add(ReadUser(reader));
        }
        await transaction.CommitAsync(cancellationToken);
        return new UserSearchResult(users, matched, page, total, active, locked, banned);
    }

    public async Task<UserDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(SelectSql + " WHERE id = @id LIMIT 1;", connection);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    public async Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(SelectSql + " ORDER BY created_at;", connection);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var list = new List<UserDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadUser(reader));
        }

        return list;
    }

    public async Task<UserDto> UpdateAsync(Guid id, UserUpdateRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET display_name = COALESCE(NULLIF(@display_name, ''), display_name),
                email = COALESCE(NULLIF(@email, ''), email),
                normalized_email = COALESCE(NULLIF(UPPER(@email), ''), normalized_email),
                user_name = COALESCE(NULLIF(@email, ''), user_name),
                normalized_user_name = COALESCE(NULLIF(UPPER(@email), ''), normalized_user_name),
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id AND row_version = @expected_row_version;
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("display_name", (object?)request.DisplayName?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("email", (object?)request.Email?.Trim().ToLowerInvariant() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("expected_row_version", request.ExpectedRowVersion);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorUserId, "user.update", id), connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return await RequireAfterMutationAsync(connection, id, affected, "User was modified by another request.", cancellationToken);
    }

    public async Task<UserDto> LockAsync(Guid id, TimeSpan duration, string? reason, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        GuardSelfMutation(actorUserId, id, "lock");
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await OrganizationOwnerGuard.EnsureUserCanBeDeactivatedAsync(connection, transaction, id, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET status = 'locked',
                lockout_end = @locked_until,
                lock_reason = @lock_reason,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id AND status NOT IN ('banned', 'disabled');
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("locked_until", DateTime.UtcNow.Add(duration));
        cmd.Parameters.AddWithValue("lock_reason", (object?)reason ?? DBNull.Value);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(actorUserId, "user.lock", id,
                    AuditLog.Metadata(("durationMinutes", (int)duration.TotalMinutes), ("reason", reason))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        await sessions.RevokeAllForUserAsync(id, cancellationToken);
        return await ResolveTransitionAsync(connection, id, affected, "Cannot lock a user that is banned or disabled.", cancellationToken);
    }

    public async Task<UserDto> UnlockAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET status = 'active',
                lockout_end = NULL,
                lock_reason = NULL,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id AND status NOT IN ('banned', 'disabled') AND status <> 'active';
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorUserId, "user.unlock", id), connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        return await ResolveTransitionAsync(connection, id, affected, "Cannot unlock a user that is banned or disabled.", cancellationToken);
    }

    public async Task<UserDto> BanAsync(Guid id, string? reason, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        GuardSelfMutation(actorUserId, id, "ban");
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await OrganizationOwnerGuard.EnsureUserCanBeDeactivatedAsync(connection, transaction, id, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET status = 'banned',
                ban_reason = @ban_reason,
                lockout_end = NULL,
                lock_reason = NULL,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id;
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("ban_reason", (object?)reason ?? DBNull.Value);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(actorUserId, "user.ban", id, AuditLog.Metadata(("reason", reason))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        await sessions.RevokeAllForUserAsync(id, cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        return await RequireAffectedUserAsync(connection, id, affected, cancellationToken);
    }

    public async Task<UserDto> UnbanAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET status = 'active',
                ban_reason = NULL,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id AND status = 'banned';
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorUserId, "user.unban", id), connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        return await ResolveIdempotentAsync(connection, id, affected, cancellationToken);
    }

    public async Task<UserDto> DisableAsync(Guid id, string? reason, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        GuardSelfMutation(actorUserId, id, "disable");
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await OrganizationOwnerGuard.EnsureUserCanBeDeactivatedAsync(connection, transaction, id, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET status = 'disabled',
                lockout_end = NULL,
                lock_reason = NULL,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id;
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(actorUserId, "user.disable", id, AuditLog.Metadata(("reason", reason))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        await sessions.RevokeAllForUserAsync(id, cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        return await RequireAffectedUserAsync(connection, id, affected, cancellationToken);
    }

    public async Task<UserDto> EnableAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET status = 'active',
                lockout_end = NULL,
                lock_reason = NULL,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id AND status <> 'banned' AND status <> 'active';
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorUserId, "user.enable", id), connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        if (affected > 0)
        {
            return (await GetAsync(id, cancellationToken))!;
        }

        var existing = await GetAsync(id, cancellationToken) ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        if (existing.Status == "banned")
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Cannot enable a banned user; unban them first.");
        }

        return existing;
    }

    public async Task<UserDto> ConfirmEmailManuallyAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET email_confirmed = true,
                status = CASE WHEN status IN ('disabled', 'locked', 'pending') THEN 'active' ELSE status END,
                lockout_end = CASE WHEN status IN ('disabled', 'locked', 'pending') THEN NULL ELSE lockout_end END,
                lock_reason = CASE WHEN status IN ('disabled', 'locked', 'pending') THEN NULL ELSE lock_reason END,
                updated_at = now(),
                row_version = row_version + 1
            WHERE id = @id AND email_confirmed = false AND status <> 'banned';
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", id);
        var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (affected > 0 && outbox is not null)
        {
            var updated = await GetUserOrNullAsync(connection, id, cancellationToken);
            if (updated is not null && !string.IsNullOrWhiteSpace(updated.Email))
            {
                await outbox.WriteAsync(
                    "identity.user",
                    id.ToString("D"),
                    IdentityEventTypes.AccountActivatedManually,
                    new
                    {
                        userId = id,
                        email = updated.Email,
                        displayName = updated.DisplayName
                    },
                    connection,
                    transaction,
                    cancellationToken);
            }
        }

        if (affected > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(actorUserId, "user.confirm_email", id),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(id);
        if (affected > 0)
        {
            return (await GetAsync(id, cancellationToken))!;
        }

        var existing = await GetAsync(id, cancellationToken)
            ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        if (existing.EmailConfirmed)
        {
            return existing;
        }

        throw new ConflictException(
            BusinessErrorCodes.Conflict,
            "Cannot confirm a banned user; unban them first.");
    }

    public async Task<UserDto> RevokeSessionsAsync(Guid id, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var existing = await GetAsync(id, cancellationToken) ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        await sessions.RevokeAllForUserAsync(id, cancellationToken);
        if (audit is not null)
        {
            await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "user.revoke_sessions", id), cancellationToken);
        }

        return existing;
    }

    private static async Task<UserDto> RequireAffectedUserAsync(
        NpgsqlConnection connection,
        Guid id,
        int affected,
        CancellationToken cancellationToken)
    {
        if (affected > 0)
        {
            await using var select = new NpgsqlCommand(SelectSql + " WHERE id = @id LIMIT 1;", connection);
            select.Parameters.AddWithValue("id", id);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadUser(reader);
            }
        }

        throw new NotFoundException(BusinessErrorCodes.UserNotFound);
    }

    private static async Task<UserDto> ResolveIdempotentAsync(
        NpgsqlConnection connection,
        Guid id,
        int affected,
        CancellationToken cancellationToken)
    {
        if (affected > 0)
        {
            await using var select = new NpgsqlCommand(SelectSql + " WHERE id = @id LIMIT 1;", connection);
            select.Parameters.AddWithValue("id", id);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadUser(reader);
            }
        }

        return (await GetUserOrNullAsync(connection, id, cancellationToken))
            ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
    }

    private static async Task<UserDto> ResolveTransitionAsync(
        NpgsqlConnection connection,
        Guid id,
        int affected,
        string conflictMessage,
        CancellationToken cancellationToken)
    {
        if (affected > 0)
        {
            await using var select = new NpgsqlCommand(SelectSql + " WHERE id = @id LIMIT 1;", connection);
            select.Parameters.AddWithValue("id", id);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadUser(reader);
            }
        }

        var existing = await GetUserOrNullAsync(connection, id, cancellationToken)
            ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        throw new ConflictException(BusinessErrorCodes.Conflict, conflictMessage);
    }

    private static async Task<UserDto> RequireAfterMutationAsync(
        NpgsqlConnection connection,
        Guid id,
        int affected,
        string conflictMessage,
        CancellationToken cancellationToken)
    {
        if (affected > 0)
        {
            await using var select = new NpgsqlCommand(SelectSql + " WHERE id = @id LIMIT 1;", connection);
            select.Parameters.AddWithValue("id", id);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadUser(reader);
            }
        }

        await using var exists = new NpgsqlCommand("SELECT 1 FROM identity.users WHERE id = @id LIMIT 1;", connection);
        exists.Parameters.AddWithValue("id", id);
        await using var existsReader = await exists.ExecuteReaderAsync(cancellationToken);
        if (!await existsReader.ReadAsync(cancellationToken))
        {
            throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        }

        throw new ConflictException(BusinessErrorCodes.Conflict, conflictMessage);
    }

    private static async Task<UserDto?> GetUserOrNullAsync(NpgsqlConnection connection, Guid id, CancellationToken cancellationToken)
    {
        await using var select = new NpgsqlCommand(SelectSql + " WHERE id = @id LIMIT 1;", connection);
        select.Parameters.AddWithValue("id", id);
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    private static void GuardSelfMutation(Guid actor, Guid target, string action)
    {
        if (actor == target)
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, $"You cannot {action} your own account.");
        }
    }

    private static UserDto ReadUser(NpgsqlDataReader reader) => new(
        reader.GetGuid(reader.GetOrdinal("id")),
        reader.IsDBNull(reader.GetOrdinal("external_subject")) ? null : reader.GetString(reader.GetOrdinal("external_subject")),
        reader.IsDBNull(reader.GetOrdinal("email")) ? null : reader.GetString(reader.GetOrdinal("email")),
        reader.IsDBNull(reader.GetOrdinal("display_name")) ? null : reader.GetString(reader.GetOrdinal("display_name")),
        reader.GetString(reader.GetOrdinal("status")),
        ReadNullableDateTime(reader, "locked_until"),
        ReadNullableString(reader, "lock_reason"),
        ReadNullableString(reader, "ban_reason"),
        reader.GetInt32(reader.GetOrdinal("failed_login_count")),
        ReadNullableDateTime(reader, "last_login_at"),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("created_at"))),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("updated_at"))),
        reader.GetInt32(reader.GetOrdinal("row_version")),
        reader.GetBoolean(reader.GetOrdinal("email_confirmed")));

    private static string? ReadNullableString(NpgsqlDataReader reader, string column) =>
        reader.IsDBNull(reader.GetOrdinal(column)) ? null : reader.GetString(reader.GetOrdinal(column));

    private static DateTime? ReadNullableDateTime(NpgsqlDataReader reader, string column) =>
        reader.IsDBNull(reader.GetOrdinal(column))
            ? null
            : DateTime.SpecifyKind(reader.GetDateTime(reader.GetOrdinal(column)), DateTimeKind.Utc);
}
