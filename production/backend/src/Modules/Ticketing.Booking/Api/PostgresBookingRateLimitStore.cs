using System.Data;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Ticketing.Booking.Api;

public sealed class PostgresBookingRateLimitStore(string connectionString)
{
    public async Task<BookingRateLimitDecision> ConsumeAsync(
        string policy,
        string actor,
        string ip,
        int actorLimit,
        int ipLimit,
        TimeSpan window,
        CancellationToken ct)
    {
        var windowMilliseconds = Math.Max(1L, (long)Math.Ceiling(window.TotalMilliseconds));
        var budgets = new[]
        {
            new Budget("actor", Hash(actor), actorLimit),
            new Budget("ip", Hash(ip), ipLimit)
        };
        Array.Sort(budgets, static (left, right) =>
        {
            var scopeOrder = string.CompareOrdinal(left.Scope, right.Scope);
            return scopeOrder != 0 ? scopeOrder : string.CompareOrdinal(left.KeyHash, right.KeyHash);
        });

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        long windowStart;
        DateTime dbNow;
        await using (var clock = new NpgsqlCommand(
            "SELECT NOW(), (FLOOR(EXTRACT(EPOCH FROM NOW()) * 1000 / @window_ms)::bigint * @window_ms)",
            connection, transaction))
        {
            clock.Parameters.AddWithValue("window_ms", windowMilliseconds);
            await using var reader = await clock.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            dbNow = DateTime.SpecifyKind(reader.GetDateTime(0), DateTimeKind.Utc);
            windowStart = reader.GetInt64(1);
        }

        foreach (var budget in budgets)
        {
            if (budget.Limit <= 0)
            {
                await transaction.RollbackAsync(ct);
                return new BookingRateLimitDecision(false, TimeSpan.FromMilliseconds(windowMilliseconds));
            }

            await using var consume = new NpgsqlCommand(
                """
                INSERT INTO "booking_rate_limit_counters" AS current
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
            consume.Parameters.AddWithValue("scope", budget.Scope);
            consume.Parameters.AddWithValue("key_hash", budget.KeyHash);
            consume.Parameters.AddWithValue("window_start", windowStart);
            consume.Parameters.AddWithValue("permit_limit", Math.Max(0, budget.Limit));

            var count = await consume.ExecuteScalarAsync(ct);
            if (count is not null)
                continue;

            await transaction.RollbackAsync(ct);
            var resetAt = DateTimeOffset.FromUnixTimeMilliseconds(windowStart + windowMilliseconds);
            var retryAfter = resetAt - new DateTimeOffset(dbNow, TimeSpan.Zero);
            if (retryAfter < TimeSpan.Zero) retryAfter = TimeSpan.Zero;
            return new BookingRateLimitDecision(false, retryAfter);
        }

        await transaction.CommitAsync(ct);
        return new BookingRateLimitDecision(true, null);
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record Budget(string Scope, string KeyHash, int Limit);
}

public sealed record BookingRateLimitDecision(bool Allowed, TimeSpan? RetryAfter);
