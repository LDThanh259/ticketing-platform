using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Cutover (Phase 11): invalidate session legacy ĐÚNG 1 LẦN. Chỉ chạy khi
/// Identity:InvalidateLegacySessionsOnStartup = true VÀ cutover_state chưa có
/// record 'legacy_session_invalidation'. Restart/deploy sau tự bỏ qua — user
/// không bị logout mỗi lần deploy.
/// </summary>
public interface ILegacySessionInvalidationJob
{
    Task RunAsync(CancellationToken cancellationToken = default);
}

public sealed class PostgresLegacySessionInvalidationJob(
    IConfiguration configuration,
    ICutoverStateStore cutoverState,
    TicketingIdentityOptions options) : ILegacySessionInvalidationJob
{
    public const string CutoverKey = "legacy_session_invalidation";

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (!options.InvalidateLegacySessionsOnStartup)
        {
            return;
        }

        if (await cutoverState.IsCompletedAsync(CutoverKey, cancellationToken))
        {
            return;
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE sessions
            SET revoked_at = now(), row_version = row_version + 1
            WHERE revoked_at IS NULL AND auth_strength <> 'oidc';
            """,
            connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);

        await cutoverState.TryMarkCompletedAsync(CutoverKey, cancellationToken);
    }
}

public sealed class InMemoryLegacySessionInvalidationJob(
    InMemorySessionStore sessions,
    ICutoverStateStore cutoverState,
    TicketingIdentityOptions options) : ILegacySessionInvalidationJob
{
    public const string CutoverKey = "legacy_session_invalidation";

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (!options.InvalidateLegacySessionsOnStartup)
        {
            return;
        }

        if (await cutoverState.IsCompletedAsync(CutoverKey, cancellationToken))
        {
            return;
        }

        foreach (var session in await sessions.ListAllAsync(cancellationToken))
        {
            if (!string.Equals(session.AuthStrength, "oidc", StringComparison.Ordinal))
            {
                await sessions.DeleteAsync(session.SessionId, cancellationToken);
            }
        }

        await cutoverState.TryMarkCompletedAsync(CutoverKey, cancellationToken);
    }
}