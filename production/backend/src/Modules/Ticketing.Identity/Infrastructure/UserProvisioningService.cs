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
        cmd.Parameters.AddWithValue("email", (object?)NormalizeEmail(email) ?? DBNull.Value);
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
}