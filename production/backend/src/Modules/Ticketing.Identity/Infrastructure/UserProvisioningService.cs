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

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.SearchPath))
        {
            builder.SearchPath = "identity,public";
        }

        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        var normalizedEmail = NormalizeEmail(email);
        Guid? subjectGuid = Guid.TryParse(externalSubject, out var parsedId) ? parsedId : null;

        var existing = await TryFindByExternalSubjectAsync(
            connection,
            externalSubject,
            subjectGuid,
            normalizedEmail,
            displayName,
            cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        // D1: No email adoption or role copying! Provisioning strictly matches by subject/id.
        var targetId = subjectGuid ?? Guid.NewGuid();

        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO identity.users (id, user_name, normalized_user_name, external_subject, email, normalized_email, display_name, status, created_at, updated_at)
            VALUES (@id, COALESCE(@email, @id::text), UPPER(COALESCE(@email, @id::text)), @external_subject, @email, UPPER(@email), @display_name, 'active', now(), now())
            ON CONFLICT (external_subject) DO UPDATE
                SET display_name = COALESCE(EXCLUDED.display_name, identity.users.display_name),
                    email = COALESCE(EXCLUDED.email, identity.users.email),
                    normalized_email = COALESCE(EXCLUDED.normalized_email, identity.users.normalized_email),
                    updated_at = now()
            RETURNING id, status;
            """,
            connection);

        cmd.Parameters.AddWithValue("id", targetId);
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
        Guid? subjectGuid,
        string? normalizedEmail,
        string? displayName,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET email = COALESCE(@email, email),
                normalized_email = COALESCE(UPPER(@email), normalized_email),
                display_name = COALESCE(@display_name, display_name),
                updated_at = now()
            WHERE external_subject = @external_subject
               OR (@has_id AND id = @id)
            RETURNING id, status;
            """,
            connection);
        cmd.Parameters.AddWithValue("external_subject", externalSubject);
        cmd.Parameters.AddWithValue("has_id", subjectGuid.HasValue);
        cmd.Parameters.AddWithValue("id", (object?)subjectGuid ?? DBNull.Value);
        cmd.Parameters.AddWithValue("email", (object?)normalizedEmail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("display_name", (object?)displayName ?? DBNull.Value);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var user = new ProvisionedUser(reader.GetGuid(0), reader.GetString(1));
        await reader.DisposeAsync();
        return user;
    }
}
