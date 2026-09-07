using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Cleanup OpenIddict token hết hạn + authorization orphan (IDENTITY-MIG-013).
/// Model EF authorization KHÔNG có ExpirationDate (xem migration InitialAuthSchema)
/// nên: token dùng EF (ExpirationDate &lt; now, batch nhỏ); authorization orphan
/// (không còn token tham chiếu và cũ hơn 7 ngày) dùng SQL raw. Chạy ở nhánh Postgres.
/// </summary>
public sealed class OpenIddictTokenCleanupWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TokenCleanupOptions options,
    ILogger<OpenIddictTokenCleanupWorker> logger) : BackgroundService
{
    public sealed record CleanupSummary(long PrunedTokens, long PrunedAuthorizations, long Backlog);

    private static readonly TimeSpan OrphanAuthorizationMinAge = TimeSpan.FromDays(7);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.IsEnabled)
        {
            logger.LogInformation("OpenIddict token cleanup disabled by configuration.");
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(1, options.IntervalMinutes));
        logger.LogInformation(
            "OpenIddict token cleanup started. Interval={IntervalMinutes}min BatchSize={BatchSize}",
            interval.TotalMinutes, options.BatchSize);

        using var timer = new PeriodicTimer(interval);
        try
        {
            await RunOnceAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // expected khi host stop
        }
        catch (Exception ex)
        {
            IdentityMetrics.TokenCleanupErrors.Add(1);
            logger.LogError(ex, "OpenIddict token cleanup failed.");
            throw;
        }
    }

    /// <summary>Một vòng cleanup; public để test/gated Postgres gọi trực tiếp.</summary>
    public async Task<CleanupSummary> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var prunedTokens = await PruneExpiredTokensAsync(db, cancellationToken);
        var prunedAuthorizations = await PruneOrphanAuthorizationsAsync(cancellationToken);

        var backlog = await CountExpiredTokensAsync(db, cancellationToken)
            + await CountOrphanAuthorizationsAsync(cancellationToken);

        IdentityMetrics.TokenCleanupPruned.Add(prunedTokens + prunedAuthorizations);
        IdentityMetrics.ReportCleanupBacklog(backlog);

        logger.LogInformation(
            "OpenIddict token cleanup run complete. PrunedTokens={PrunedTokens} PrunedAuthorizations={PrunedAuthorizations} Backlog={Backlog}",
            prunedTokens, prunedAuthorizations, backlog);

        return new CleanupSummary(prunedTokens, prunedAuthorizations, backlog);
    }

    private async Task<long> PruneExpiredTokensAsync(AuthDbContext db, CancellationToken cancellationToken)
    {
        long pruned = 0;
        var now = DateTimeOffset.UtcNow;
        while (!cancellationToken.IsCancellationRequested)
        {
            var batch = await db.OpenIddictTokens
                .Where(t => t.ExpirationDate != null && t.ExpirationDate < now)
                .OrderBy(t => t.Id)
                .Take(options.BatchSize)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            db.OpenIddictTokens.RemoveRange(batch);
            await db.SaveChangesAsync(cancellationToken);
            pruned += batch.Count;
        }

        return pruned;
    }

    /// <summary>
    /// Xoá authorization không còn token nào tham chiếu và đã cũ (CreationDate
    /// &lt; now-7d) — bảng auth.openiddict_authorizations dùng cột PascalCase.
    /// </summary>
    private async Task<long> PruneOrphanAuthorizationsAsync(CancellationToken cancellationToken)
    {
        long pruned = 0;
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);

        while (!cancellationToken.IsCancellationRequested)
        {
            await using var select = new NpgsqlCommand(
                """
                SELECT a."Id"
                FROM auth.openiddict_authorizations a
                WHERE a."CreationDate" < @min_age
                  AND NOT EXISTS (
                      SELECT 1 FROM auth.openiddict_tokens t
                      WHERE t."AuthorizationId" = a."Id")
                LIMIT @batch_size;
                """,
                connection);
            select.Parameters.AddWithValue("min_age", DateTime.UtcNow - OrphanAuthorizationMinAge);
            select.Parameters.AddWithValue("batch_size", options.BatchSize);

            var ids = new List<Guid>();
            await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    ids.Add(reader.GetGuid(0));
                }
            }

            if (ids.Count == 0)
            {
                break;
            }

            await using var delete = new NpgsqlCommand(
                "DELETE FROM auth.openiddict_authorizations WHERE \"Id\" = ANY(@ids);",
                connection);
            delete.Parameters.AddWithValue("ids", ids.ToArray());
            await delete.ExecuteNonQueryAsync(cancellationToken);
            pruned += ids.Count;
        }

        return pruned;
    }

    private static async Task<long> CountExpiredTokensAsync(AuthDbContext db, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return await db.OpenIddictTokens
            .CountAsync(t => t.ExpirationDate != null && t.ExpirationDate < now, cancellationToken);
    }

    private async Task<long> CountOrphanAuthorizationsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var count = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM auth.openiddict_authorizations a
            WHERE a."CreationDate" < @min_age
              AND NOT EXISTS (
                  SELECT 1 FROM auth.openiddict_tokens t
                  WHERE t."AuthorizationId" = a."Id");
            """,
            connection);
        count.Parameters.AddWithValue("min_age", DateTime.UtcNow - OrphanAuthorizationMinAge);
        var result = await count.ExecuteScalarAsync(cancellationToken);
        return result is long value ? value : 0;
    }
}
