using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using Ticketing.Identity.Application;

namespace Ticketing.Identity.Infrastructure;

public interface ISessionStore
{
    /// <summary>Lưu phiên đăng nhập.</summary>
    Task SaveAsync(SessionData session, CancellationToken cancellationToken = default);
    /// <summary>Lấy phiên đăng nhập theo mã phiên.</summary>
    Task<SessionData?> GetAsync(string sessionId, CancellationToken cancellationToken = default);
    /// <summary>Thu hồi phiên đăng nhập theo mã phiên.</summary>
    Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default);
    /// <summary>Thu hồi tất cả phiên đăng nhập của người dùng.</summary>
    Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed class InMemorySessionStore : ISessionStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SessionData> _store = new();

    /// <summary>Lưu phiên đăng nhập vào bộ nhớ.</summary>
    public Task SaveAsync(SessionData session, CancellationToken cancellationToken = default)
    {
        _store[session.SessionId] = session;
        return Task.CompletedTask;
    }

    /// <summary>Lấy phiên đăng nhập trong bộ nhớ theo mã phiên.</summary>
    public Task<SessionData?> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        _store.TryGetValue(sessionId, out var data);
        return Task.FromResult(data);
    }

    /// <summary>Xóa phiên đăng nhập khỏi bộ nhớ.</summary>
    public Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        _store.TryRemove(sessionId, out _);
        return Task.CompletedTask;
    }

    /// <summary>Lấy danh sách tất cả phiên đăng nhập đang lưu trong bộ nhớ.</summary>
    public Task<IReadOnlyList<SessionData>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        var all = _store.Values.ToList();
        return Task.FromResult<IReadOnlyList<SessionData>>(all);
    }

    /// <summary>Xóa khỏi bộ nhớ tất cả phiên thuộc về người dùng.</summary>
    public Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        foreach (var key in _store.Keys)
        {
            if (_store.TryGetValue(key, out var data) && data.UserId == userId)
            {
                _store.TryRemove(key, out _);
            }
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Postgres session store. SessionId (the cookie value) is an opaque random
/// secret; only its SHA-256 hash (sessions.id_hash) is persisted and used for
/// lookups. GetAsync never throws for malformed input — it simply returns null
/// when no session matches, is revoked, or has expired.
/// </summary>
public sealed class PostgresSessionStore(
    IConfiguration configuration,
    IDataProtectionProvider dataProtectionProvider) : ISessionStore
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector("Ticketing.Sessions.v1");

    /// <summary>Lưu phiên vào PostgreSQL, băm mã phiên và mã hóa các token.</summary>
    public async Task SaveAsync(SessionData session, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO sessions (
                id, id_hash, user_id, guest_id, auth_strength, external_subject,
                access_token_encrypted, refresh_token_encrypted, id_token_encrypted,
                expires_at, revoked_at, last_seen_at, created_at)
            VALUES (
                @id, @id_hash, @user_id, @guest_id, @auth_strength, @external_subject,
                @access, @refresh, @id_token,
                @expires_at, NULL, now(), now())
            ON CONFLICT (id_hash) DO UPDATE SET
                user_id = EXCLUDED.user_id,
                guest_id = EXCLUDED.guest_id,
                auth_strength = EXCLUDED.auth_strength,
                external_subject = EXCLUDED.external_subject,
                access_token_encrypted = EXCLUDED.access_token_encrypted,
                refresh_token_encrypted = EXCLUDED.refresh_token_encrypted,
                id_token_encrypted = EXCLUDED.id_token_encrypted,
                expires_at = EXCLUDED.expires_at,
                revoked_at = NULL,
                last_seen_at = now();
            """,
            connection);

        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("id_hash", SessionTokenHasher.Hash(session.SessionId));
        cmd.Parameters.AddWithValue("user_id", (object?)session.UserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("guest_id", (object?)session.GuestId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("auth_strength", session.AuthStrength);
        cmd.Parameters.AddWithValue("external_subject", (object?)session.ExternalSubject ?? DBNull.Value);
        cmd.Parameters.AddWithValue("access", (object?)Protect(session.AccessToken) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("refresh", (object?)Protect(session.RefreshToken) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("id_token", (object?)Protect(session.IdToken) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("expires_at", session.ExpiresAt.UtcDateTime);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Lấy phiên còn hiệu lực theo mã phiên từ PostgreSQL.</summary>
    public async Task<SessionData?> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, user_id, guest_id, auth_strength, external_subject,
                   access_token_encrypted, refresh_token_encrypted, id_token_encrypted,
                   expires_at, revoked_at
            FROM sessions
            WHERE id_hash = @id_hash
            LIMIT 1;
            """,
            connection);
        cmd.Parameters.AddWithValue("id_hash", SessionTokenHasher.Hash(sessionId));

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
            ExternalSubject = reader.IsDBNull(reader.GetOrdinal("external_subject")) ? null : reader.GetString(reader.GetOrdinal("external_subject")),
            AuthStrength = reader.GetString(reader.GetOrdinal("auth_strength")),
            AccessToken = Unprotect(reader, "access_token_encrypted"),
            RefreshToken = Unprotect(reader, "refresh_token_encrypted"),
            IdToken = Unprotect(reader, "id_token_encrypted"),
            ExpiresAt = expiresAt
        };
    }

    /// <summary>Đánh dấu phiên là đã bị thu hồi trong PostgreSQL.</summary>
    public async Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE sessions
            SET revoked_at = now()
            WHERE id_hash = @id_hash AND revoked_at IS NULL;
            """,
            connection);
        cmd.Parameters.AddWithValue("id_hash", SessionTokenHasher.Hash(sessionId));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Đánh dấu tất cả phiên của người dùng là đã bị thu hồi.</summary>
    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE sessions
            SET revoked_at = now()
            WHERE user_id = @user_id AND revoked_at IS NULL;
            """,
            connection);
        cmd.Parameters.AddWithValue("user_id", userId);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Mở kết nối đến PostgreSQL bằng chuỗi kết nối đã cấu hình.</summary>
    private async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required for PostgresSessionStore.");
        }

        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>Mã hóa giá trị bằng Data Protection; trả về null nếu giá trị rỗng.</summary>
    private string? Protect(string? value) =>
        string.IsNullOrEmpty(value) ? null : _protector.Protect(value);

    /// <summary>Giải mã giá trị token lấy từ cột của bản ghi phiên.</summary>
    private string? Unprotect(NpgsqlDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return _protector.Unprotect(reader.GetString(ordinal));
    }
}

public static class Pkce
{
    /// <summary>Tạo chuỗi verifier ngẫu nhiên dùng trong quy trình PKCE.</summary>
    public static string CreateVerifier()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(bytes);
    }

    /// <summary>Tạo challenge SHA-256 dạng Base64 URL-safe từ verifier.</summary>
    public static string CreateChallenge(string verifier)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(verifier));
        return Base64UrlEncode(hash);
    }

    /// <summary>Mã hóa mảng byte thành chuỗi Base64 URL-safe.</summary>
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
    /// <summary>Tuần tự hóa và bảo vệ trạng thái đăng nhập OIDC.</summary>
    public static string Protect(IDataProtector protector, OidcLoginState state) =>
        protector.Protect(JsonSerializer.Serialize(state));

    /// <summary>Giải mã và khôi phục trạng thái đăng nhập OIDC đã được bảo vệ.</summary>
    public static OidcLoginState Unprotect(IDataProtector protector, string payload) =>
        JsonSerializer.Deserialize<OidcLoginState>(protector.Unprotect(payload))
        ?? throw new InvalidOperationException("Invalid OIDC login state.");
}
