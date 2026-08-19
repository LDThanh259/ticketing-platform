using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketing.Notification.Infrastructure.Persistence;

namespace Ticketing.Notification.Workers;

/// <summary>
/// Chạy seed template một lần khi host khởi động.
/// Graceful: nếu DB chưa kết nối được sẽ log và bỏ qua (fallback vẫn hoạt động).
/// </summary>
public sealed class NotificationInitializer : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<NotificationInitializer> _logger;

    public NotificationInitializer(
        IServiceProvider serviceProvider,
        ILogger<NotificationInitializer> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<NotificationDataSeeder>();
            await seeder.SeedAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected khi stop.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Notification seeding failed; module will use fallback templates.");
        }
    }
}
