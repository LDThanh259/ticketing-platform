using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Ticketing.Identity.Application.Import;

namespace Ticketing.Identity.Infrastructure.Import;

/// <summary>
/// Postgres implementation của import store (IDENTITY-MIG-012). Toàn bộ SQL raw
/// trên một connection; mỗi batch một transaction (upsert auth.users + outbox
/// reset + audit), nên failure giữa chừng rollback đúng batch đang chạy và run
/// trước đó đã commit là idempotent khi rerun.
/// </summary>
public sealed class PostgresKeycloakUserImportStore(IConfiguration configuration, IAuditLogService audit)
    : IKeycloakUserImportStore
{
    public async Task<KeycloakUserImportSnapshot> LoadSnapshotAsync(
        IReadOnlyList<string> subjects,
        IReadOnlyList<string> normalizedEmails,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);

        var businessBySubject = new Dictionary<string, BusinessUserMatch>(StringComparer.OrdinalIgnoreCase);
        if (subjects.Count > 0)
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT external_subject, id, email, display_name, status
                FROM users
                WHERE external_subject = ANY(@subjects);
                """,
                connection);
            cmd.Parameters.AddWithValue("subjects", subjects.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                businessBySubject[reader.GetString(0)] = new BusinessUserMatch(
                    reader.GetGuid(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4));
            }
        }

        var authBySubject = new Dictionary<string, AuthUserState>(StringComparer.OrdinalIgnoreCase);
        if (subjects.Count > 0)
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT legacy_keycloak_subject, id, normalized_email, email_confirmed, password_reset_required
                FROM identity.users
                WHERE legacy_keycloak_subject = ANY(@subjects);
                """,
                connection);
            cmd.Parameters.AddWithValue("subjects", subjects.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                authBySubject[reader.GetString(0)] = new AuthUserState(
                    reader.GetGuid(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(0),
                    reader.GetBoolean(3),
                    reader.GetBoolean(4));
            }
        }

        var authByEmail = new Dictionary<string, AuthUserState>(StringComparer.OrdinalIgnoreCase);
        if (normalizedEmails.Count > 0)
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT normalized_email, id, legacy_keycloak_subject, email_confirmed, password_reset_required
                FROM identity.users
                WHERE normalized_email = ANY(@emails);
                """,
                connection);
            cmd.Parameters.AddWithValue("emails", normalizedEmails.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var email = reader.GetString(0);
                authByEmail[email] = new AuthUserState(
                    reader.GetGuid(1),
                    email,
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetBoolean(3),
                    reader.GetBoolean(4));
            }
        }

        var pendingResetUserIds = new HashSet<Guid>();
        if (businessBySubject.Count > 0)
        {
            var userIds = businessBySubject.Values.Select(b => b.UserId).ToArray();
            await using var cmd = new NpgsqlCommand(
                """
                SELECT DISTINCT (payload_json ->> 'userId')::uuid
                FROM outbox_events
                WHERE event_type = 'identity.password_reset_requested'
                  AND status = 'pending'
                  AND created_at > now() - interval '7 days'
                  AND (payload_json ->> 'userId')::uuid = ANY(@user_ids);
                """,
                connection);
            cmd.Parameters.AddWithValue("user_ids", userIds);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                pendingResetUserIds.Add(reader.GetGuid(0));
            }
        }

        return new KeycloakUserImportSnapshot(
            businessBySubject,
            authBySubject,
            authByEmail,
            pendingResetUserIds);
    }

    public async Task<KeycloakUserImportBatchResult> ApplyBatchAsync(
        IReadOnlyList<KeycloakUserWriteAction> actions,
        IReadOnlyList<string> resetTokens,
        CancellationToken cancellationToken = default)
    {
        if (actions.Count == 0)
        {
            return new KeycloakUserImportBatchResult(0, 0);
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var applied = 0;
        var queued = 0;
        for (var i = 0; i < actions.Count; i++)
        {
            var action = actions[i];
            var token = i < resetTokens.Count ? resetTokens[i] : null;

            await UpsertAuthUserAsync(connection, transaction, action, cancellationToken);
            applied++;

            if (action.QueuePasswordReset && !string.IsNullOrEmpty(token))
            {
                var queuedNow = await EnqueuePasswordResetAsync(
                    connection, transaction, action.BusinessUserId, action.NormalizedEmail, token, cancellationToken);
                if (queuedNow)
                {
                    queued++;
                }
            }

            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(
                    null,
                    "identity.import." + (action.Kind == KeycloakUserWriteKind.Insert ? "user_inserted" : "user_updated"),
                    action.BusinessUserId,
                    AuditLog.Metadata(("kind", action.Kind.ToString()), ("resetQueued", action.QueuePasswordReset))),
                connection,
                transaction,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new KeycloakUserImportBatchResult(applied, queued);
    }

    public async Task<KeycloakUserImportReconcileResult> ReconcileAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);

        await using var authCountCmd = new NpgsqlCommand("SELECT count(*) FROM identity.users;", connection);
        var authCount = (long)(await authCountCmd.ExecuteScalarAsync(cancellationToken) ?? 0L);

        await using var publicCountCmd = new NpgsqlCommand("SELECT count(*) FROM identity.users;", connection);
        var publicCount = (long)(await publicCountCmd.ExecuteScalarAsync(cancellationToken) ?? 0L);

        await using var pendingCmd = new NpgsqlCommand(
            """
            SELECT count(*) FROM outbox_events
            WHERE event_type = 'identity.password_reset_requested' AND status = 'pending';
            """,
            connection);
        var pending = (long)(await pendingCmd.ExecuteScalarAsync(cancellationToken) ?? 0L);

        await using var digestCmd = new NpgsqlCommand(
            """
            SELECT md5(string_agg(normalized_email, E'\n' ORDER BY normalized_email))
            FROM identity.users
            WHERE normalized_email IS NOT NULL;
            """,
            connection);
        var digest = (await digestCmd.ExecuteScalarAsync(cancellationToken) as string) ?? string.Empty;

        return new KeycloakUserImportReconcileResult(authCount, publicCount, pending, digest);
    }

    private static async Task UpsertAuthUserAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        KeycloakUserWriteAction action,
        CancellationToken cancellationToken)
    {
        var securityStamp = action.QueuePasswordReset
            ? NewSecurityStamp()
            : null;
        var concurrencyStamp = Guid.NewGuid().ToString("n");

        if (action.Kind == KeycloakUserWriteKind.Insert)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO identity.users (
                    id, user_name, normalized_user_name, email, normalized_email, email_confirmed,
                    password_hash, security_stamp, concurrency_stamp, phone_number, phone_number_confirmed,
                    two_factor_enabled, lockout_end, lockout_enabled, access_failed_count,
                    legacy_keycloak_subject, password_reset_required, created_at, updated_at)
                VALUES (
                    @id, @email, @normalized_email, @email, @normalized_email, @email_confirmed,
                    NULL, @security_stamp, @concurrency_stamp, NULL, FALSE,
                    FALSE, NULL, TRUE, 0,
                    @subject, TRUE, now(), now())
                ON CONFLICT (id) DO UPDATE SET
                    user_name = EXCLUDED.user_name,
                    normalized_user_name = EXCLUDED.normalized_user_name,
                    email = EXCLUDED.email,
                    normalized_email = EXCLUDED.normalized_email,
                    email_confirmed = EXCLUDED.email_confirmed,
                    security_stamp = EXCLUDED.security_stamp,
                    concurrency_stamp = EXCLUDED.concurrency_stamp,
                    legacy_keycloak_subject = COALESCE(EXCLUDED.legacy_keycloak_subject, identity.users.legacy_keycloak_subject),
                    password_reset_required = TRUE,
                    updated_at = now();
                """,
                connection, transaction);
            AddAuthParameters(cmd, action, securityStamp, concurrencyStamp);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var updateCmd = new NpgsqlCommand(
            """
            UPDATE identity.users
            SET user_name = @email,
                normalized_user_name = @normalized_email,
                email = @email,
                normalized_email = @normalized_email,
                email_confirmed = @email_confirmed,
                security_stamp = COALESCE(@security_stamp, security_stamp),
                concurrency_stamp = @concurrency_stamp,
                legacy_keycloak_subject = @subject,
                password_reset_required = TRUE,
                updated_at = now()
            WHERE id = @id;
            """,
            connection, transaction);
        AddAuthParameters(updateCmd, action, securityStamp, concurrencyStamp);
        updateCmd.Parameters.AddWithValue("id", action.BusinessUserId);
        await updateCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddAuthParameters(
        NpgsqlCommand cmd,
        KeycloakUserWriteAction action,
        string? securityStamp,
        string concurrencyStamp)
    {
        cmd.Parameters.AddWithValue("id", action.BusinessUserId);
        cmd.Parameters.AddWithValue("email", action.NormalizedEmail);
        cmd.Parameters.AddWithValue("normalized_email", action.NormalizedEmail);
        cmd.Parameters.AddWithValue("email_confirmed", action.EmailVerified);
        cmd.Parameters.AddWithValue("subject", action.Subject);
        cmd.Parameters.AddWithValue("security_stamp", (object?)securityStamp ?? DBNull.Value);
        cmd.Parameters.AddWithValue("concurrency_stamp", concurrencyStamp);
    }

    private static async Task<bool> EnqueuePasswordResetAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        string email,
        string token,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            userId,
            email,
            token,
            purpose = "password_reset"
        });

        // Idempotency: không tạo event trùng khi đã có reset đang pending (7 ngày).
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO outbox_events (id, event_type, payload_json, status, retry_count, created_at)
            SELECT gen_random_uuid(), 'identity.password_reset_requested', @payload, 'pending', 0, now()
            WHERE NOT EXISTS (
                SELECT 1 FROM outbox_events existing
                WHERE existing.event_type = 'identity.password_reset_requested'
                  AND existing.status = 'pending'
                  AND existing.payload_json ->> 'userId' = @user_id
                  AND existing.created_at > now() - interval '7 days'
            );
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, payload);
        cmd.Parameters.AddWithValue("user_id", userId.ToString());
        var inserted = await cmd.ExecuteNonQueryAsync(cancellationToken);
        return inserted > 0;
    }

    private static string NewSecurityStamp()
    {
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
