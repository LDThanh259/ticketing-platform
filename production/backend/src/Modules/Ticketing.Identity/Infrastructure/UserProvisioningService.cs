using System.Collections.Concurrent;
using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Finds or creates the user backing an OIDC subject. Session persistence must
/// not create users implicitly; login flows go through this service instead.
/// </summary>
public interface IUserProvisioningService
{
    Task<ProvisionedUser> FindOrCreateAsync(
        string externalSubject,
        string? email,
        string? displayName,
        CancellationToken cancellationToken = default);
}

public sealed record ProvisionedUser(Guid UserId, string Status);

/// <summary>
/// In-memory provisioning for tests and environments without Postgres, backed
/// by the shared InMemoryUserStore so created users are visible to status and
/// admin services and are imported into InMemoryRbacStore.KnownUsers.
/// </summary>
public sealed class InMemoryUserProvisioningService : IUserProvisioningService
{
    private readonly InMemoryUserStore _store;

    /// <summary>Subject -> internal user id mapping. Tests may seed it directly.</summary>
    public ConcurrentDictionary<string, Guid> Users => _store.UsersBySubject;

    public InMemoryUserProvisioningService(InMemoryUserStore? store = null)
    {
        _store = store ?? new InMemoryUserStore(new InMemoryRbacStore());
    }

    public Task<ProvisionedUser> FindOrCreateAsync(
        string externalSubject,
        string? email,
        string? displayName,
        CancellationToken cancellationToken = default)
    {
        var row = _store.FindOrCreate(externalSubject, email, displayName);
        return Task.FromResult(new ProvisionedUser(row.Id, row.Status));
    }
}

/// <summary>Postgres provisioning backed by the users table.</summary>
public sealed class PostgresUserProvisioningService(IConfiguration configuration) : IUserProvisioningService
{
    public async Task<ProvisionedUser> FindOrCreateAsync(
        string externalSubject,
        string? email,
        string? displayName,
        CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required for PostgresUserProvisioningService.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var normalizedEmail = NormalizeEmail(email);
        var existing = await TryFindByExternalSubjectAsync(
            connection,
            externalSubject,
            normalizedEmail,
            displayName,
            cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        if (normalizedEmail is not null)
        {
            var adopted = await TryAdoptByEmailAsync(
                connection,
                externalSubject,
                normalizedEmail,
                displayName,
                cancellationToken);
            if (adopted is not null)
            {
                return adopted;
            }
        }

        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO users (id, external_subject, email, display_name, status, created_at)
            VALUES (@id, @external_subject, @email, @display_name, 'active', now())
            ON CONFLICT (external_subject) DO UPDATE
                SET display_name = COALESCE(EXCLUDED.display_name, users.display_name),
                    email = COALESCE(EXCLUDED.email, users.email)
            RETURNING id, status;
            """,
            connection);

        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("external_subject", externalSubject);
        cmd.Parameters.AddWithValue("email", (object?)normalizedEmail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("display_name", (object?)displayName ?? DBNull.Value);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("Failed to provision user for external subject.");
        }

        return new ProvisionedUser(reader.GetGuid(0), reader.GetString(1));
    }

    private static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static async Task<ProvisionedUser?> TryFindByExternalSubjectAsync(
        NpgsqlConnection connection,
        string externalSubject,
        string? normalizedEmail,
        string? displayName,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE users
            SET email = COALESCE(@email, email),
                display_name = COALESCE(@display_name, display_name),
                updated_at = now()
            WHERE external_subject = @external_subject
            RETURNING id, status;
            """,
            connection);
        cmd.Parameters.AddWithValue("external_subject", externalSubject);
        cmd.Parameters.AddWithValue("email", (object?)normalizedEmail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("display_name", (object?)displayName ?? DBNull.Value);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var user = new ProvisionedUser(reader.GetGuid(0), reader.GetString(1));
        await reader.DisposeAsync();

        if (normalizedEmail is not null)
        {
            await CopyAssignmentsFromEmailUserAsync(connection, user.UserId, normalizedEmail, cancellationToken);
        }

        return user;
    }

    private static async Task<ProvisionedUser?> TryAdoptByEmailAsync(
        NpgsqlConnection connection,
        string externalSubject,
        string normalizedEmail,
        string? displayName,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE users
            SET external_subject = @external_subject,
                display_name = COALESCE(@display_name, display_name),
                updated_at = now()
            WHERE email = @email
              AND external_subject <> @external_subject
            RETURNING id, status;
            """,
            connection);
        cmd.Parameters.AddWithValue("external_subject", externalSubject);
        cmd.Parameters.AddWithValue("email", normalizedEmail);
        cmd.Parameters.AddWithValue("display_name", (object?)displayName ?? DBNull.Value);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new ProvisionedUser(reader.GetGuid(0), reader.GetString(1));
    }

    private static async Task CopyAssignmentsFromEmailUserAsync(
        NpgsqlConnection connection,
        Guid targetUserId,
        string normalizedEmail,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            WITH source_users AS (
                SELECT id
                FROM users
                WHERE email = @email
                  AND id <> @target_user_id
            )
            INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
            SELECT gen_random_uuid(), @target_user_id, ur.role_id, ur.org_id, ur.assigned_by, now(), 1
            FROM user_roles ur
            JOIN source_users su ON su.id = ur.user_id
            WHERE NOT EXISTS (
                SELECT 1
                FROM user_roles existing
                WHERE existing.user_id = @target_user_id
                  AND existing.role_id = ur.role_id
                  AND existing.org_id IS NOT DISTINCT FROM ur.org_id
            );

            WITH source_users AS (
                SELECT id
                FROM users
                WHERE email = @email
                  AND id <> @target_user_id
            )
            INSERT INTO user_permissions (id, user_id, permission_id, org_id, effect, assigned_by, assigned_at, row_version)
            SELECT gen_random_uuid(), @target_user_id, up.permission_id, up.org_id, up.effect, up.assigned_by, now(), 1
            FROM user_permissions up
            JOIN source_users su ON su.id = up.user_id
            WHERE NOT EXISTS (
                SELECT 1
                FROM user_permissions existing
                WHERE existing.user_id = @target_user_id
                  AND existing.permission_id = up.permission_id
                  AND existing.org_id IS NOT DISTINCT FROM up.org_id
            );
            """,
            connection);
        cmd.Parameters.AddWithValue("target_user_id", targetUserId);
        cmd.Parameters.AddWithValue("email", normalizedEmail);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
