using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIddict.Abstractions;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Cleanup OpenIddict token/authorization cũ/hết hạn (IDENTITY-MIG-013).
/// Dùng manager chuẩn OpenIddict 5.4 (IOpenIddictTokenManager/AuthorizationManager
/// PruneAsync — EF store chạy batch, xử lý đúng cả token Status=invalid không có
/// ExpirationDate lẫn authorization invalid/ad-hoc không còn token). Chạy ở nhánh
/// Postgres (nơi AddOpenIddict().AddCore().UseEntityFrameworkCore đăng ký manager).
/// </summary>
public sealed class OpenIddictTokenCleanupWorker(
    IServiceScopeFactory scopeFactory,
    TokenCleanupOptions options,
    ILogger<OpenIddictTokenCleanupWorker> logger) : BackgroundService
{
    public sealed record CleanupSummary(long PrunedTokens, long PrunedAuthorizations, long Backlog);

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
        var tokenManager = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var authorizationManager = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();

        var threshold = DateTimeOffset.UtcNow;
        var prunedTokens = await tokenManager.PruneAsync(threshold, cancellationToken);
        var prunedAuthorizations = await authorizationManager.PruneAsync(threshold, cancellationToken);

        // Backlog = số token còn hết hạn sau vòng prune (snapshot cho gauge).
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var backlog = await db.OpenIddictTokens.CountAsync(
            t => t.ExpirationDate != null && t.ExpirationDate < threshold, cancellationToken);

        IdentityMetrics.TokenCleanupPruned.Add(prunedTokens + prunedAuthorizations);
        IdentityMetrics.ReportCleanupBacklog(backlog);

        logger.LogInformation(
            "OpenIddict token cleanup run complete. PrunedTokens={PrunedTokens} PrunedAuthorizations={PrunedAuthorizations} Backlog={Backlog}",
            prunedTokens, prunedAuthorizations, backlog);

        return new CleanupSummary(prunedTokens, prunedAuthorizations, backlog);
    }
}
