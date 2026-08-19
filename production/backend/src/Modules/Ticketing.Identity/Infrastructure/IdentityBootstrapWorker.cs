using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketing.Identity.Infrastructure.Persistence;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Startup job cho nhánh Postgres: áp dụng migration (nếu Migrations:ApplyOnStartup),
/// seed roles/permissions, bootstrap admin, rồi chạy cutover invalidate session legacy.
/// Fail-fast: nếu seed thất bại, host không khởi động với RBAC thiếu.
/// </summary>
public sealed class IdentityBootstrapWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IIdentitySeeder _seeder;
    private readonly IBootstrapAdminService _bootstrapAdmin;
    private readonly ILegacySessionInvalidationJob _legacyInvalidation;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IdentityBootstrapWorker> _logger;

    public IdentityBootstrapWorker(
        IServiceScopeFactory scopeFactory,
        IIdentitySeeder seeder,
        IBootstrapAdminService bootstrapAdmin,
        ILegacySessionInvalidationJob legacyInvalidation,
        IConfiguration configuration,
        ILogger<IdentityBootstrapWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _seeder = seeder;
        _bootstrapAdmin = bootstrapAdmin;
        _legacyInvalidation = legacyInvalidation;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (_configuration.GetValue<bool>("Migrations:ApplyOnStartup", false))
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                await db.Database.MigrateAsync(stoppingToken);
                _logger.LogInformation("EF migrations applied.");
            }

            await _seeder.SeedAsync(stoppingToken);
            await _bootstrapAdmin.BootstrapAsync(stoppingToken);
            await _legacyInvalidation.RunAsync(stoppingToken);
            _logger.LogInformation("Identity bootstrap completed: seed + bootstrap admin + cutover.");
        }
        catch (OperationCanceledException)
        {
            // Expected khi host stop.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Identity bootstrap failed.");
            throw;
        }
    }
}