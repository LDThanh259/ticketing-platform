using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Workers;

/// <summary>
/// Worker quét các thông báo đã lên lịch (ScheduledNotification) và gửi khi đến giờ.
/// Dùng snapshot content lưu sẵn (không render lại); lỗi sẽ đánh dấu Failed.
/// </summary>
public sealed class ScheduledNotificationWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IDateTimeProvider _dateTime;
    private readonly ILogger<ScheduledNotificationWorker> _logger;
    private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(5);

    public ScheduledNotificationWorker(
        IServiceProvider serviceProvider,
        IDateTimeProvider dateTime,
        ILogger<ScheduledNotificationWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _dateTime = dateTime;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Scheduled Notification Worker started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessScheduledNotificationsAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Scheduled Notification Worker is stopping");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing scheduled notifications");
            }

            try
            {
                await Task.Delay(_checkInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ProcessScheduledNotificationsAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<INotificationDbContext>();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var dueNotifications = await context.ScheduledNotifications
            .Where(s => s.Status == ScheduledNotificationStatus.Pending
                        && s.ScheduledAt <= _dateTime.UtcNow)
            .OrderBy(s => s.ScheduledAt)
            .Take(100)
            .ToListAsync(cancellationToken);

        if (dueNotifications.Count == 0)
        {
            return;
        }

        _logger.LogInformation(
            "Processing {Count} scheduled notifications", dueNotifications.Count);

        foreach (var scheduled in dueNotifications)
        {
            try
            {
                await notificationService.SendScheduledNotificationAsync(scheduled);
                _logger.LogInformation(
                    "Scheduled notification {ScheduleId} sent successfully", scheduled.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error sending scheduled notification {ScheduleId}", scheduled.Id);
                scheduled.MarkAsFailed();
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
