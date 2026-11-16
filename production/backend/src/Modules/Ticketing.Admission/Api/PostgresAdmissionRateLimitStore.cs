using System.Data;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Ticketing.Admission.Api;

public sealed class PostgresAdmissionRateLimitStore(string connectionString)
{
    private const int CleanupBatchSize = 1_000;

    public async Task<AdmissionRateLimitDecision> ConsumeAsync(
        string policy,
        string scope,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        var windowMilliseconds = Math.Max(1L, (long)Math.Ceiling(window.TotalMilliseconds));
        if (permitLimit <= 0)
            return new AdmissionRateLimitDecision(false, TimeSpan.FromMilliseconds(windowMilliseconds));

        var keyHash = Hash(partitionKey);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        long windowStart;
        DateTime databaseNow;
        await using (var clock = new NpgsqlCommand(
            "SELECT NOW(), (FLOOR(EXTRACT(EPOCH FROM NOW()) * 1000 / @window_ms)::bigint * @window_ms)",
            connection,
            transaction))
        {
            clock.Parameters.AddWithValue("window_ms", windowMilliseconds);
            await using var reader = await clock.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            databaseNow = DateTime.SpecifyKind(reader.GetDateTime(0), DateTimeKind.Utc);
            windowStart = reader.GetInt64(1);
        }

        await using var consume = new NpgsqlCommand(
            """
            INSERT INTO "admission_rate_limit_counters" AS current
                ("Policy", "Scope", "KeyHash", "WindowStartUnixMilliseconds", "Count")
            VALUES (@policy, @scope, @key_hash, @window_start, 1)
            ON CONFLICT ("Policy", "Scope", "KeyHash", "WindowStartUnixMilliseconds")
            DO UPDATE SET "Count" = current."Count" + 1
            WHERE current."Count" < @permit_limit
            RETURNING "Count"
            """,
            connection,
            transaction);
        consume.Parameters.AddWithValue("policy", policy);
        consume.Parameters.AddWithValue("scope", scope);
        consume.Parameters.AddWithValue("key_hash", keyHash);
        consume.Parameters.AddWithValue("window_start", windowStart);
        consume.Parameters.AddWithValue("permit_limit", permitLimit);

        var count = await consume.ExecuteScalarAsync(cancellationToken);
        if (count is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new AdmissionRateLimitDecision(true, null);
        }

        await transaction.RollbackAsync(cancellationToken);
        var resetAt = DateTimeOffset.FromUnixTimeMilliseconds(windowStart + windowMilliseconds);
        var retryAfter = resetAt - new DateTimeOffset(databaseNow, TimeSpan.Zero);
        if (retryAfter < TimeSpan.Zero) retryAfter = TimeSpan.Zero;
        return new AdmissionRateLimitDecision(false, retryAfter);
    }

    public async Task<int> DeleteExpiredAsync(long retentionMilliseconds, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            WITH expired AS (
                SELECT "Policy", "Scope", "KeyHash", "WindowStartUnixMilliseconds"
                FROM "admission_rate_limit_counters"
                WHERE "WindowStartUnixMilliseconds" <
                    FLOOR(EXTRACT(EPOCH FROM NOW()) * 1000)::bigint - @retention_ms
                ORDER BY "WindowStartUnixMilliseconds"
                LIMIT @batch_size
                FOR UPDATE SKIP LOCKED
            )
            DELETE FROM "admission_rate_limit_counters" AS current
            USING expired
            WHERE current."Policy" = expired."Policy"
              AND current."Scope" = expired."Scope"
              AND current."KeyHash" = expired."KeyHash"
              AND current."WindowStartUnixMilliseconds" = expired."WindowStartUnixMilliseconds"
            """,
            connection);
        command.Parameters.AddWithValue("retention_ms", retentionMilliseconds);
        command.Parameters.AddWithValue("batch_size", CleanupBatchSize);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

public sealed record AdmissionRateLimitDecision(bool Allowed, TimeSpan? RetryAfter);
