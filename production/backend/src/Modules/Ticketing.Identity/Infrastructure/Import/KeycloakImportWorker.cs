using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketing.Identity.Application.Import;

namespace Ticketing.Identity.Infrastructure.Import;

/// <summary>
/// Trigger một lần cho import Keycloak user (IDENTITY-MIG-012). Chỉ được đăng
/// ký khi "Identity:KeycloakImport:FilePath" có giá trị (xem IdentityModuleExtensions).
/// Dry-run mặc định; chuyển "Identity:KeycloakImport:Mode" = Write để ghi.
/// </summary>
public sealed class KeycloakImportWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<KeycloakImportWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = configuration.GetSection("Identity:KeycloakImport").Get<KeycloakImportOptions>()
            ?? new KeycloakImportOptions();
        if (!options.IsEnabled)
        {
            return;
        }

        var mode = string.Equals(options.Mode, "Write", StringComparison.OrdinalIgnoreCase)
            ? KeycloakImportMode.Write
            : KeycloakImportMode.DryRun;

        using var scope = scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IKeycloakUserImportService>();
        var report = await service.ImportAsync(options.FilePath!, mode, options.BatchSize, stoppingToken);

        if (report.Error is not null)
        {
            logger.LogError("Keycloak user import failed. File={File} Mode={Mode} Error={Error}", options.FilePath, mode, report.Error);
        }
        else if (!report.Succeeded)
        {
            logger.LogWarning(
                "Keycloak user import rejected by validation. File={File} Mode={Mode} Blocking={Blocking}",
                options.FilePath, mode, string.Join(" ", report.BlockingErrors));
        }
        else
        {
            logger.LogInformation(
                "Keycloak user import complete. File={File} Mode={Mode} Source={Source} Insert={Insert} Update={Update} Skip={Skip} Queued={Queued} Applied={Applied}",
                options.FilePath, mode, report.SourceRowCount, report.PlannedInsertCount,
                report.PlannedUpdateCount, report.PlannedSkipCount, report.QueuedCount, report.AppliedCount);
        }
    }
}
