using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using Ticketing.Identity.Application;

namespace Ticketing.Identity.Infrastructure;

public interface ISessionStore
{
    Task SaveAsync(SessionData session, CancellationToken cancellationToken = default);
    Task<SessionData?> GetAsync(string sessionId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default);
}

public sealed class InMemorySessionStore : ISessionStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SessionData> _store = new();

    public Task SaveAsync(SessionData session, CancellationToken cancellationToken = default)
    {
        _store[session.SessionId] = session;
        return Task.CompletedTask;
    }

    public Task<SessionData?> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        _store.TryGetValue(sessionId, out var data);
        return Task.FromResult(data);
    }

    public Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        _store.TryRemove(sessionId, out _);
        return Task.CompletedTask;
    }
}

public sealed class PostgresSessionStore(
    IConfiguration configuration,
    IDataProtectionProvider dataProtectionProvider) : ISessionStore
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector("Ticketing.Sessions.v1");

    public async Task SaveAsync(SessionData session, CancellationToken cancellationToken = default)
    {
        var cs = RequireConnectionString();
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(cancellationToken);

        Guid? userId = session.UserId;
        if (userId is Guid candidateUserId)
        {
            await using var upsertUser = new NpgsqlCommand(
                """
                INSERT INTO users (id, external_subject, display_name, status)
                VALUES (@id, @external_subject, @display_name, 'active')
                ON CONFLICT (external_subject) DO UPDATE
                    SET display_name = COALESCE(EXCLUDED.display_name, users.display_name)
                RETURNING id;
                """,
                connection);
            upsertUser.Parameters.AddWithValue("id", candidateUserId);
            upsertUser.Parameters.AddWithValue("external_subject", session.ExternalSubject ?? candidateUserId.ToString("n"));
            upsertUser.Parameters.AddWithValue("display_name", (object?)session.ExternalSubject ?? DBNull.Value);
            userId = (Guid)(await upsertUser.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("Failed to persist user for session."));
        }

        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO sessions (
                id, id_hash, user_id, guest_id, auth_strength,
                access_token_encrypted, refresh_token_encrypted, id_token_encrypted,
                expires_at, revoked_at, last_seen_at, created_at)
            VALUES (
                @id, @id_hash, @user_id, @guest_id, @auth_strength,
                @access, @refresh, @id_token,
                @expires_at, NULL, now(), now())
            ON CONFLICT (id) DO UPDATE SET
                user_id = EXCLUDED.user_id,
                guest_id = EXCLUDED.guest_id,
                auth_strength = EXCLUDED.auth_strength,
                access_token_encrypted = EXCLUDED.access_token_encrypted,
                refresh_token_encrypted = EXCLUDED.refresh_token_encrypted,
                id_token_encrypted = EXCLUDED.id_token_encrypted,
                expires_at = EXCLUDED.expires_at,
                revoked_at = NULL,
                last_seen_at = now();
            """,
            connection);

        var id = ParseGuid(session.SessionId);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("id_hash", Hash(session.SessionId));
        cmd.Parameters.AddWithValue("user_id", (object?)userId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("guest_id", (object?)session.GuestId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("auth_strength", session.AuthStrength);
        cmd.Parameters.AddWithValue("access", (object?)Protect(session.AccessToken) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("refresh", (object?)Protect(session.RefreshToken) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("id_token", (object?)Protect(session.IdToken) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("expires_at", session.ExpiresAt.UtcDateTime);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<SessionData?> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var cs = RequireConnectionString();
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, user_id, guest_id, auth_strength,
                   access_token_encrypted, refresh_token_encrypted, id_token_encrypted,
                   expires_at, revoked_at
            FROM sessions
            WHERE id = @id
            LIMIT 1;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", ParseGuid(sessionId));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        if (!reader.IsDBNull(reader.GetOrdinal("revoked_at")))
        {
            return null;
        }

        var expiresAt = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(reader.GetOrdinal("expires_at")), DateTimeKind.Utc));
        if (expiresAt <= DateTimeOffset.UtcNow)
        {
            return null;
        }

        return new SessionData
        {
            SessionId = sessionId,
            UserId = reader.IsDBNull(reader.GetOrdinal("user_id")) ? null : reader.GetGuid(reader.GetOrdinal("user_id")),
            GuestId = reader.IsDBNull(reader.GetOrdinal("guest_id")) ? null : reader.GetGuid(reader.GetOrdinal("guest_id")),
            AuthStrength = reader.GetString(reader.GetOrdinal("auth_strength")),
            AccessToken = Unprotect(reader, "access_token_encrypted"),
            RefreshToken = Unprotect(reader, "refresh_token_encrypted"),
            IdToken = Unprotect(reader, "id_token_encrypted"),
            ExpiresAt = expiresAt
        };
    }

    public async Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var cs = RequireConnectionString();
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = new NpgsqlCommand(
            """
            UPDATE sessions
            SET revoked_at = now()
            WHERE id = @id AND revoked_at IS NULL;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", ParseGuid(sessionId));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private string RequireConnectionString()
    {
        var cs = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(cs))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required for PostgresSessionStore.");
        }

        return cs;
    }

    private string? Protect(string? value) =>
        string.IsNullOrEmpty(value) ? null : _protector.Protect(value);

    private string? Unprotect(NpgsqlDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return _protector.Unprotect(reader.GetString(ordinal));
    }

    private static Guid ParseGuid(string sessionId) =>
        Guid.TryParseExact(sessionId, "N", out var id) || Guid.TryParse(sessionId, out id)
            ? id
            : throw new ArgumentException("Session id must be a GUID.", nameof(sessionId));

    private static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

public static class Pkce
{
    public static string CreateVerifier()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(bytes);
    }

    public static string CreateChallenge(string verifier)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(verifier));
        return Base64UrlEncode(hash);
    }

    public static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class OidcLoginState
{
    public string CodeVerifier { get; init; } = null!;
    public string ReturnUrl { get; init; } = "/";
    public string State { get; init; } = null!;
}

public static class OidcLoginStateCodec
{
    public static string Protect(IDataProtector protector, OidcLoginState state) =>
        protector.Protect(JsonSerializer.Serialize(state));

    public static OidcLoginState Unprotect(IDataProtector protector, string payload) =>
        JsonSerializer.Deserialize<OidcLoginState>(protector.Unprotect(payload))
        ?? throw new InvalidOperationException("Invalid OIDC login state.");
}
