using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Implementation của INotificationService.
/// - Không dùng Outbox: lưu Notification rồi dispatch trực tiếp theo từng kênh.
/// - Idempotency at-least-once: chỉ gửi khi chưa có log Success cho (NotificationId, Channel),
///   được enforce thêm bằng unique partial index ở tầng DB.
/// - Resolve kênh dựa trên template config + preference thật + dữ liệu user (email/phone/device token).
/// </summary>
public class NotificationService : INotificationService
{
    private readonly INotificationDbContext _context;
    private readonly IDateTimeProvider _dateTime;
    private readonly ILogger<NotificationService> _logger;
    private readonly ITemplateService _templateService;
    private readonly INotificationTemplateResolver _templateResolver;
    private readonly ITemplateRenderingService _templateRenderingService;
    private readonly IUserPreferenceService _preferenceService;
    private readonly IEmailService _emailService;
    private readonly ISmsService _smsService;
    private readonly IPushNotificationService _pushService;
    private readonly ISignalRNotificationService _signalRService;

    public NotificationService(
        INotificationDbContext context,
        IDateTimeProvider dateTime,
        ILogger<NotificationService> logger,
        ITemplateService templateService,
        INotificationTemplateResolver templateResolver,
        ITemplateRenderingService templateRenderingService,
        IUserPreferenceService preferenceService,
        IEmailService emailService,
        ISmsService smsService,
        IPushNotificationService pushService,
        ISignalRNotificationService signalRService)
    {
        _context = context;
        _dateTime = dateTime;
        _logger = logger;
        _templateService = templateService;
        _templateResolver = templateResolver;
        _templateRenderingService = templateRenderingService;
        _preferenceService = preferenceService;
        _emailService = emailService;
        _smsService = smsService;
        _pushService = pushService;
        _signalRService = signalRService;
    }

    public async Task<NotificationEntity> CreateNotificationAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        NotificationType type,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal,
        Guid? eventId = null)
    {
        // Chọn template ở BACKEND tại thời điểm dispatch theo phạm vi: không tin
        // template key/nội dung do client gửi lên.
        var resolution = await _templateResolver.ResolveAsync(templateCode, eventId);

        // Người quản trị đã cấu hình key này và chủ động tắt gửi → không gửi, và KHÔNG
        // tự rơi xuống template mặc định của tầng dưới.
        if (resolution.Suppressed)
        {
            _logger.LogInformation(
                "Notification {TemplateCode} is disabled by configuration for event {EventId}; not sending.",
                templateCode, eventId);
            throw new NotificationSuppressedException(templateCode);
        }

        var template = resolution.Template;

        NotificationContent content;
        Guid? templateId = null;

        if (template != null)
        {
            templateId = template.Id;
            content = await _templateRenderingService.RenderAsync(template, data);
        }
        else
        {
            _logger.LogWarning(
                "Template {TemplateCode} not found for event {EventId}; using fallback content.",
                templateCode, eventId);
            content = NotificationFallbackDefaults.Render(templateCode, data);
        }

        var notification = NotificationEntity.Create(
            userId, templateId, content, type, data, actionCode, payload, attachments,
            priority, _dateTime.UtcNow.AddHours(72));

        _context.Notifications.Add(notification);
        await _context.SaveChangesAsync();

        var channels = await ResolveDeliveryChannelsAsync(userId, template, type);
        await DispatchAsync(notification, channels);

        _logger.LogInformation(
            "Created notification {NotificationId} for user {UserId} with {ChannelCount} channel(s)",
            notification.Id, userId, channels.Count);

        return notification;
    }

    public async Task<NotificationEntity> CreateManualNotificationAsync(
        Guid userId,
        NotificationContent content,
        NotificationType type,
        List<NotificationChannel> channels,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal)
    {
        var notification = NotificationEntity.Create(
            userId, null, content, type, new Dictionary<string, object>(),
            actionCode, payload, attachments, priority, _dateTime.UtcNow.AddHours(72));

        _context.Notifications.Add(notification);
        await _context.SaveChangesAsync();

        await DispatchAsync(notification, channels.Distinct().ToList());
        return notification;
    }

    public async Task<ScheduledNotification> ScheduleNotificationAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        NotificationType type,
        DateTime scheduledAt,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null)
    {
        if (scheduledAt <= _dateTime.UtcNow)
        {
            throw new ValidationException(
                BusinessErrorCodes.ScheduledTimeInPast,
                "Scheduled time must be in the future.");
        }

        var template = await _templateService.GetTemplateAsync(templateCode)
            ?? throw new NotFoundException(
                BusinessErrorCodes.TemplateNotFound,
                $"Template '{templateCode}' not found or inactive.");

        var content = await _templateRenderingService.RenderAsync(template, data);

        // Clone data: không mutate dictionary của caller.
        var clonedData = new Dictionary<string, object>(data);
        if (!string.IsNullOrEmpty(actionCode))
        {
            clonedData["_ActionCode"] = actionCode;
        }

        if (payload != null)
        {
            clonedData["_Payload"] = payload;
        }

        if (attachments is { Count: > 0 })
        {
            clonedData["_Attachments"] = attachments
                .Select(a => new { a.FileName, a.FilePath, a.ContentType, a.FileSize })
                .ToList();
        }

        var scheduled = ScheduledNotification.Create(
            userId, template.Id, content, type, scheduledAt, "UTC", 3, clonedData);

        _context.ScheduledNotifications.Add(scheduled);
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Scheduled notification {ScheduleId} for user {UserId} at {ScheduledAt}",
            scheduled.Id, userId, scheduledAt);

        return scheduled;
    }

    public async Task<NotificationEntity> SendScheduledNotificationAsync(ScheduledNotification scheduled)
    {
        if (scheduled.Status != ScheduledNotificationStatus.Pending)
        {
            throw new DomainException(
                BusinessErrorCodes.Conflict,
                "Scheduled notification is not pending.");
        }

        if (!scheduled.IsDue())
        {
            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                "Scheduled notification is not due yet.");
        }

        var template = await _templateService.GetByIdAsync(scheduled.TemplateId);
        var channels = await ResolveDeliveryChannelsAsync(scheduled.UserId, template, scheduled.Type);

        var notification = NotificationEntity.Create(
            scheduled.UserId,
            scheduled.TemplateId,
            scheduled.Content,
            scheduled.Type,
            scheduled.Data,
            priority: NotificationPriority.Normal,
            expiredAt: _dateTime.UtcNow.AddHours(72));

        _context.Notifications.Add(notification);
        await _context.SaveChangesAsync();

        await DispatchAsync(notification, channels);

        scheduled.MarkAsSent();
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Sent scheduled notification {ScheduleId} as notification {NotificationId}",
            scheduled.Id, notification.Id);

        return notification;
    }

    public async Task<NotificationPreview> PreviewNotificationAsync(
        string templateCode,
        Dictionary<string, object> data)
    {
        var template = await _templateService.GetTemplateAsync(templateCode)
            ?? throw new NotFoundException(
                BusinessErrorCodes.TemplateNotFound,
                $"Template '{templateCode}' not found or inactive.");

        var content = await _templateRenderingService.RenderAsync(template, data);

        return new NotificationPreview
        {
            PushTitle = content.PushTitle,
            PushContent = content.PushContent,
            EmailSubject = content.EmailSubject,
            EmailBody = content.EmailBody,
            SmsContent = content.SmsContent
        };
    }

    public async Task MarkAsReadAsync(Guid notificationId, Guid userId)
    {
        var notification = await _context.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId)
            ?? throw new NotFoundException(
                BusinessErrorCodes.NotificationNotFound,
                "Notification not found.");

        notification.MarkAsRead();
        await _context.SaveChangesAsync();

        await _signalRService.NotifyNotificationReadAsync(userId, notificationId);

        _logger.LogInformation(
            "Marked notification {NotificationId} as read for user {UserId}",
            notificationId, userId);
    }

    public async Task<bool> CancelScheduledNotificationAsync(Guid scheduleId, Guid userId)
    {
        var scheduled = await _context.ScheduledNotifications
            .FirstOrDefaultAsync(s => s.Id == scheduleId && s.UserId == userId);

        if (scheduled == null)
        {
            return false;
        }

        scheduled.Cancel();
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Cancelled scheduled notification {ScheduleId} for user {UserId}",
            scheduleId, userId);

        return true;
    }

    private async Task<List<NotificationChannel>> ResolveDeliveryChannelsAsync(
        Guid userId,
        NotificationTemplate? template,
        NotificationType type)
    {
        // InApp luôn được gửi.
        var channels = new List<NotificationChannel> { NotificationChannel.InApp };

        if (template == null)
        {
            return channels;
        }

        var preference = await _preferenceService.GetPreferenceAsync(userId, type);

        if (template.IsPushEnabled)
        {
            if (preference.EnableApp && await _context.UserDeviceTokens
                    .AnyAsync(t => t.UserId == userId && t.IsActive && t.DeviceType == DeviceType.Mobile))
            {
                channels.Add(NotificationChannel.FcmApp);
            }

            if (preference.EnableWeb && await _context.UserDeviceTokens
                    .AnyAsync(t => t.UserId == userId && t.IsActive && t.DeviceType == DeviceType.Web))
            {
                channels.Add(NotificationChannel.FcmWeb);
            }
        }

        if (template.IsEmailEnabled && preference.EnableEmail
            && !string.IsNullOrWhiteSpace(await GetUserEmailAsync(userId)))
        {
            channels.Add(NotificationChannel.Email);
        }

        if (template.IsSmsEnabled
            && !string.IsNullOrWhiteSpace(await GetUserPhoneAsync(userId)))
        {
            channels.Add(NotificationChannel.Sms);
        }

        return channels;
    }

    private async Task DispatchAsync(NotificationEntity notification, IReadOnlyList<NotificationChannel> channels)
    {
        foreach (var channel in channels)
        {
            // Idempotency in-process.
            if (notification.HasSuccessfulLogForChannel(channel))
            {
                continue;
            }

            try
            {
                var dispatched = await DispatchChannelAsync(notification, channel);
                notification.AddLog(
                    channel,
                    dispatched ? NotificationLogStatus.Success : NotificationLogStatus.Skipped);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to dispatch channel {Channel} for notification {NotificationId}",
                    channel, notification.Id);
                notification.AddLog(channel, NotificationLogStatus.Failed, ex.Message);
            }
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // Unique partial index (NotificationId, Channel) — instance khác đã gửi.
            _logger.LogWarning(ex,
                "Duplicate dispatch detected for notification {NotificationId}; skipping log save.",
                notification.Id);
        }
    }

    private async Task<bool> DispatchChannelAsync(NotificationEntity notification, NotificationChannel channel)
    {
        switch (channel)
        {
            case NotificationChannel.InApp:
                await _signalRService.SendNotificationToUserAsync(notification.UserId, notification);
                return true;

            case NotificationChannel.Email:
            {
                var email = await GetUserEmailAsync(notification.UserId);
                if (string.IsNullOrWhiteSpace(email))
                {
                    return false;
                }

                await _emailService.SendEmailAsync(
                    email,
                    notification.GetTitle(NotificationChannel.Email),
                    notification.GetContent(NotificationChannel.Email));
                return true;
            }

            case NotificationChannel.Sms:
            {
                var phone = await GetUserPhoneAsync(notification.UserId);
                if (string.IsNullOrWhiteSpace(phone))
                {
                    return false;
                }

                await _smsService.SendSmsAsync(phone, notification.GetContent(NotificationChannel.Sms));
                return true;
            }

            case NotificationChannel.FcmApp:
            case NotificationChannel.FcmWeb:
            {
                var deviceType = channel == NotificationChannel.FcmApp
                    ? DeviceType.Mobile
                    : DeviceType.Web;

                var tokens = await _context.UserDeviceTokens
                    .Where(t => t.UserId == notification.UserId
                                && t.IsActive
                                && t.DeviceType == deviceType)
                    .Select(t => t.Token)
                    .ToListAsync();

                if (tokens.Count == 0)
                {
                    return false;
                }

                var data = new Dictionary<string, string>();
                foreach (var (key, value) in notification.Payload)
                {
                    data[key] = value?.ToString() ?? string.Empty;
                }

                if (!string.IsNullOrEmpty(notification.ActionCode))
                {
                    data["actionCode"] = notification.ActionCode;
                }

                if (!string.IsNullOrEmpty(notification.GetImageUrl(channel)))
                {
                    data["imageUrl"] = notification.GetImageUrl(channel)!;
                }

                var result = await _pushService.SendAsync(
                    tokens,
                    notification.GetTitle(channel),
                    notification.GetContent(channel),
                    data,
                    notification.Priority,
                    ttlHours: 72,
                    collapseKey: notification.Id.ToString("n"));

                if (result.InvalidTokens.Count > 0)
                {
                    await DeactivateInvalidTokensAsync(result.InvalidTokens);
                }

                return result.SuccessCount > 0;
            }

            default:
                return false;
        }
    }

    private async Task DeactivateInvalidTokensAsync(List<string> tokens)
    {
        var invalid = await _context.UserDeviceTokens
            .Where(t => tokens.Contains(t.Token) && t.IsActive)
            .ToListAsync();

        foreach (var token in invalid)
        {
            token.Deactivate();
        }

        if (invalid.Count > 0)
        {
            _logger.LogInformation("Deactivated {Count} invalid device token(s).", invalid.Count);
        }
    }

    private Task<string?> GetUserEmailAsync(Guid userId)
        => _context.NotificationUsers
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync();

    private Task<string?> GetUserPhoneAsync(Guid userId)
        => _context.NotificationUsers
            .Where(u => u.Id == userId)
            .Select(u => u.PhoneNumber)
            .FirstOrDefaultAsync();
}
