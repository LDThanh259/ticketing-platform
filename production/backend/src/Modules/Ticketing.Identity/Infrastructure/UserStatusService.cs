using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Outcome of a user status access check.</summary>
public sealed record UserAccessStatus(Guid UserId, string Status, DateTime? LockedUntil)
{
    /// <summary>
    /// True when the user must be denied sign-in or session refresh:
    /// permanently for banned/disabled, or until LockedUntil for locked.
    /// An expired lock is reset by CheckAccessAsync and reports active here.
    /// </summary>
    public bool IsBlocked =>
        Status is "banned" or "disabled" ||
        (Status == "locked" && LockedUntil is { } until && until > DateTime.UtcNow);
}

/// <summary>
/// Enforces the users.status lifecycle at sign-in and session refresh:
/// banned/disabled are rejected permanently; locked is rejected while the lock
/// window is active; an expired lock is cleared atomically (locked_until and
/// lock_reason) as part of CheckAccessAsync — no background auto-unlock job.
/// The 'pending' status is not enforced yet (no verification flow exists).
/// </summary>
public interface IUserStatusService
{
    /// <summary>
    /// Checks whether the user may sign in / continue a session. A locked user
    /// whose lock window has elapsed is unlocked as part of this call.
    /// </summary>
    Task<UserAccessStatus> CheckAccessAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Records a successful sign-in: last_login_at now, failed_login_count reset.</summary>
    Task RecordSuccessfulLoginAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// In-memory status service for tests and environments without Postgres, backed
/// by the shared InMemoryUserStore so admin mutations are visible to the same
/// lifecycle checks. Unknown users default to active (provisioning creates users
/// as active).
/// </summary>
public sealed class InMemoryUserStatusService : IUserStatusService
{
    public sealed record UserStatusRow(string Status, DateTime? LockedUntil, DateTime? LastLoginAt);

    private readonly InMemoryUserStore _store;

    public InMemoryUserStatusService(InMemoryUserStore? store = null)
    {
        _store = store ?? new InMemoryUserStore(new InMemoryRbacStore());
    }

    /// <summary>Seeds (or overwrites) the status for a user in tests.</summary>
    public void Seed(Guid userId, string status, DateTime? lockedUntil = null) =>
        _store.Seed(userId, status, lockedUntil);

    public UserStatusRow? Get(Guid userId)
    {
        var row = _store.Get(userId);
        return row is null ? null : new UserStatusRow(row.Status, row.LockedUntil, row.LastLoginAt);
    }

    public Task<UserAccessStatus> CheckAccessAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var row = _store.Get(userId);
        if (row is null)
        {
            return Task.FromResult(new UserAccessStatus(userId, "active", null));
        }

        if (row.Status == "locked" && row.LockedUntil is { } until && until <= DateTime.UtcNow)
        {
            var reset = _store.Update(userId, current => current with
            {
                Status = "active",
                LockedUntil = null,
                LockReason = null
            });
            return Task.FromResult(new UserAccessStatus(userId, reset.Status, null));
        }

        return Task.FromResult(new UserAccessStatus(userId, row.Status, row.LockedUntil));
    }

    public Task RecordSuccessfulLoginAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (_store.Get(userId) is null)
        {
            _store.Seed(userId, "active");
        }

        _store.Update(userId, current => current with
        {
            LastLoginAt = DateTime.UtcNow,
            FailedLoginCount = 0
        });
        return Task.CompletedTask;
    }
}

/// <summary>Postgres status service backed by the users table.</summary>
public sealed class PostgresUserStatusService(IConfiguration configuration) : IUserStatusService
{
    public async Task<UserAccessStatus> CheckAccessAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        string status;
        DateTime? lockedUntil;

        await using (var select = new NpgsqlCommand(
            "SELECT status, locked_until FROM users WHERE id = @id LIMIT 1;", connection))
        {
            select.Parameters.AddWithValue("id", userId);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new NotFoundException(BusinessErrorCodes.UserNotFound);
            }

            status = reader.GetString(reader.GetOrdinal("status"));
            var ordinal = reader.GetOrdinal("locked_until");
            lockedUntil = reader.IsDBNull(ordinal)
                ? null
                : DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc);
        }

        if (status == "locked" && lockedUntil is { } until && until <= DateTime.UtcNow)
        {
            await using var reset = new NpgsqlCommand(
                """
                UPDATE users
                SET locked_until = NULL,
                    lock_reason = NULL,
                    updated_at = now()
                WHERE id = @id AND locked_until = @locked_until;
                """,
                connection);
            reset.Parameters.AddWithValue("id", userId);
            reset.Parameters.AddWithValue("locked_until", until);
            await reset.ExecuteNonQueryAsync(cancellationToken);
            return new UserAccessStatus(userId, "active", null);
        }

        return new UserAccessStatus(userId, status, lockedUntil);
    }

    public async Task RecordSuccessfulLoginAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE users
            SET last_login_at = now(),
                failed_login_count = 0,
                last_failed_login_at = NULL,
                updated_at = now()
            WHERE id = @id;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", userId);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required for PostgresUserStatusService.");
        }

        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}