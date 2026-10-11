using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;

namespace Ticketing.Notification.Workers;

/// <summary>
/// Worker quét các thông báo đã lên lịch (ScheduledNotification) và gửi khi đến giờ.
///Dùng snapshot content lưu sẵn (không render lại).
///
/// <para><b>Claim nguyên tử, không đọc rồi gửi.</b> Trước đây worker <c>SELECT</c> các lịch
/// Pending rồi gửi ngay. Chạy nhiều replica API thì mọi worker cùng thấy cùng một lịch và
/// cùng tạo thông báo cho người dùng. Nay mỗi lịch được <c>UPDATE ... WHERE Id = @id
/// AND Status = 'Pending'</c> để giành quyền; <c>Status</c> đổi sang <c>Processing</c> và
/// chỉ worker thắng mới gửi. Worker thua chỉ đơn giản bỏ qua lịch đó.</para>
///
/// <para><b>Lỗi không kết thúc lịch.</b> Lần gửi hỏng sẽ đưa lịch về Pending kèm số lần thử
/// và mốc thử lại có backoff, cho tới khi hết <c>MaxRetries</c> mới chuyển Failed. Trước đây
/// một lần lỗi là mất thông báo vĩnh viễn dù provider chỉ hỏng tạm thời.</para>
/// </summary>
public sealed class ScheduledNotificationWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IDateTimeProvider _dateTime;
    private readonly ILogger<ScheduledNotificationWorker> _logger;
    private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ProcessingLease = TimeSpan.FromMinutes(15);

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

        var scanTime = _dateTime.UtcNow;
        var staleProcessingAt = scanTime - ProcessingLease;

        var candidates = await context.ScheduledNotifications
            .AsNoTracking()
            .Where(s => s.ScheduledAt <= scanTime
                        && (s.Status == ScheduledNotificationStatus.Pending
                            || (s.Status == ScheduledNotificationStatus.Processing
                                && s.UpdatedAt <= staleProcessingAt)))
            .OrderBy(s => s.ScheduledAt)
            .Take(100)
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            return;
        }

        var claimed = 0;
        var deferred = 0;

        foreach (var candidate in candidates)
        {
            var claimTime = _dateTime.UtcNow;
            var staleClaimTime = claimTime - ProcessingLease;

            if (candidate.Status == ScheduledNotificationStatus.Pending && IsBackingOff(candidate, claimTime))
            {
                deferred++;
                continue;
            }

            if (!await TryClaimAsync(context, candidate.Id, claimTime, staleClaimTime, cancellationToken))
            {
                // Worker khác đã giành lịch này — bỏ qua, không phải lỗi.
                continue;
            }

            claimed++;
            await SendClaimedAsync(context, notificationService, candidate.Id, claimTime, cancellationToken);
        }

        _logger.LogInformation(
            "Scheduled notification sweep: {CandidateCount} due, {Claimed} claimed, {Deferred} backing off.",
            candidates.Count, claimed, deferred);
    }

    /// <summary>
    /// Giành quyền gửi một lịch. <c>ExecuteUpdateAsync</c> phát ra thành một câu UPDATE có điều
    /// kiện nên chỉ đúng một worker nhận được số hàng = 1; các worker còn lại nhận 0.
    /// </summary>
    private static async Task<bool> TryClaimAsync(
        INotificationDbContext context,
        Guid scheduleId,
        DateTime now,
        DateTime staleProcessingAt,
        CancellationToken cancellationToken)
    {
        var claimed = await context.ScheduledNotifications
            .Where(s => s.Id == scheduleId
                        && (s.Status == ScheduledNotificationStatus.Pending
                            || (s.Status == ScheduledNotificationStatus.Processing
                                && s.UpdatedAt <= staleProcessingAt)))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(s => s.Status, ScheduledNotificationStatus.Processing)
                    .SetProperty(s => s.UpdatedAt, now),
                cancellationToken);

        return claimed == 1;
    }

    /// <summary>
    /// Lịch đang chờ backoff sau một lần gửi hỏng. Mốc thử lại nằm trong cột jsonb <c>Data</c>
    /// nên lọc được ở tầng ứng dụng, trước khi giành quyền.
    /// </summary>
    private static bool IsBackingOff(ScheduledNotification candidate, DateTime now)
        => candidate.NextAttemptAtUtc() is { } at && at > now;

    private async Task SendClaimedAsync(
        INotificationDbContext context,
        INotificationService notificationService,
        Guid scheduleId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var scheduled = await context.ScheduledNotifications
            .FirstOrDefaultAsync(s => s.Id == scheduleId, cancellationToken);

        if (scheduled is null)
        {
            return;
        }

        try
        {
            await notificationService.SendScheduledNotificationAsync(scheduled);
            _logger.LogInformation(
                "Scheduled notification {ScheduleId} sent successfully", scheduleId);
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (NotificationDeliveryFailedException ex)
        {
            await HandleFailedSendAsync(context, scheduled, now, ex.Errors, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending scheduled notification {ScheduleId}", scheduleId);
            await HandleFailedSendAsync(context, scheduled, now, new Dictionary<NotificationChannel, string>
            {
                [NotificationChannel.InApp] = ex.Message
            }, cancellationToken);
        }
    }

    /// <summary>
    /// Ghi nhận lần gửi hỏng: còn lượt thì quay về Pending kèm backoff, hết lượt thì Failed.
    /// </summary>
    private async Task HandleFailedSendAsync(
        INotificationDbContext context,
        ScheduledNotification scheduled,
        DateTime now,
        IReadOnlyDictionary<NotificationChannel, string> errors,
        CancellationToken cancellationToken)
    {
        var hasRetryLeft = scheduled.RecordFailedAttempt(now);
        await context.SaveChangesAsync(cancellationToken);

        var channelSummary = string.Join(", ", errors.Keys);

        if (hasRetryLeft)
        {
            _logger.LogWarning(
                "Scheduled notification {ScheduleId} failed on {Channels}; retry {Attempt}/{Max} at {NextAttempt}.",
                scheduled.Id, channelSummary, scheduled.RetryCount, scheduled.MaxRetries,
                scheduled.NextAttemptAtUtc());
        }
        else
        {
            _logger.LogError(
                "Scheduled notification {ScheduleId} failed permanently on {Channels} after {Attempts} attempt(s).",
                scheduled.Id, channelSummary, scheduled.RetryCount);
        }
    }
}
