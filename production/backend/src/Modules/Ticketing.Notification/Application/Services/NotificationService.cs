using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ticketing.Core.Contracts;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;
using Ticketing.Infrastructure.Outbox;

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
    private readonly IEventBannerUrlReader? _eventBannerUrlReader;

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
        ISignalRNotificationService signalRService,
        IEventBannerUrlReader? eventBannerUrlReader = null)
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
        _eventBannerUrlReader = eventBannerUrlReader;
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
        Guid? eventId = null,
        string? dedupKey = null,
        CancellationToken cancellationToken = default)
    {
        // Recheck current configuration on every attempt, including retries, so an
        // administrator can suppress delivery after the original attempt.
        var resolution = await _templateResolver.ResolveAsync(templateCode, eventId, cancellationToken);
        if (resolution.Suppressed)
        {
            _logger.LogInformation(
                "Notification {TemplateCode} is disabled by configuration for event {EventId}; not sending.",
                templateCode, eventId);
            throw new NotificationSuppressedException(templateCode);
        }

        // Lần gọi lại sau một lần gửi hỏng phải gặp LẠI đúng thông báo cũ để chỉ gửi lại
        // kênh chưa thành công. Nếu không, mỗi vòng retry sẽ tạo một bản ghi mới và người
        // dùng nhận trùng thông báo.
        if (dedupKey is not null)
        {
            var existing = await LoadForRetryAsync(NotificationDedupKey.ToNotificationId(dedupKey), cancellationToken);
            if (existing is not null)
            {
                await DispatchAsync(
                    existing, await ResolveDeliveryChannelsAsync(userId, resolution.Template, type), cancellationToken);
                return existing;
            }
        }

        // Chọn template ở BACKEND tại thời điểm dispatch theo phạm vi: không tin
        // template key/nội dung do client gửi lên.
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
            dedupKey is null ? Guid.NewGuid() : NotificationDedupKey.ToNotificationId(dedupKey),
            userId, templateId, content, type, data, actionCode, payload, attachments,
            priority, _dateTime.UtcNow.AddHours(72), eventId);

        _context.Notifications.Add(notification);
        await _context.SaveChangesAsync(cancellationToken);

        var channels = await ResolveDeliveryChannelsAsync(userId, template, type);
        await DispatchAsync(notification, channels, cancellationToken);

        _logger.LogInformation(
            "Created notification {NotificationId} for user {UserId} with {ChannelCount} channel(s)",
            notification.Id, userId, channels.Count);

        return notification;
    }

    public async Task SendEssentialEmailAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        Guid eventId,
        string dedupKey,
        IReadOnlyList<EmailAttachment> qrImages,
        CancellationToken cancellationToken = default,
        Guid? eventBannerMediaId = null,
        string? recipientEmail = null)
    {
        if (qrImages.Count == 0)
            throw new ArgumentException("Essential ticket email requires a QR image for every ticket.", nameof(qrImages));

        var notificationId = NotificationDedupKey.ToNotificationId(dedupKey);
        var notification = await _context.Notifications
            .Include(n => n.Logs)
            .FirstOrDefaultAsync(n => n.Id == notificationId, cancellationToken);

        if (notification?.HasSuccessfulLogForChannel(NotificationChannel.Email) == true)
            return;

        string body;
        string subject;
        Guid? templateId = null;
        if (notification is not null)
        {
            body = notification.Content.EmailBody ?? string.Empty;
            subject = notification.Content.EmailSubject ?? string.Empty;
            templateId = notification.TemplateId;
        }
        else
        {
            var resolution = await _templateResolver.ResolveAsync(templateCode, eventId, cancellationToken);
            var template = resolution.Suppressed ? null : resolution.Template;
            var bannerUrl = IsEventSpecificTemplate(template, eventId) && eventBannerMediaId is { } mediaId
                ? await GetEventBannerUrlAsync(eventId, mediaId, cancellationToken)
                : null;
            var safeHtmlData = data.ToDictionary(
                pair => pair.Key,
                pair => pair.Key == "TicketListHtml"
                    ? pair.Value
                    : (object)HtmlEncoder.Default.Encode(pair.Value?.ToString() ?? string.Empty),
                StringComparer.Ordinal);
            safeHtmlData["EventBannerUrl"] = HtmlEncoder.Default.Encode(bannerUrl ?? string.Empty);

            if (template?.GetCurrentVersion() is { } version)
            {
                templateId = template.Id;
                subject = version.RenderField(version.EmailSubject, data);
                body = version.RenderField(version.EmailHtmlContent, safeHtmlData);
            }
            else
            {
                var fallback = NotificationFallbackDefaults.GetFallbackDefinition(templateCode);
                subject = fallback?.Title is { } fallbackTitle
                    ? RenderTemplate(fallbackTitle, data)
                    : "Vé điện tử";
                body = templateCode == NotificationTemplateConstants.BookingSucceeded
                    ? RenderTemplate(NotificationFallbackDefaults.BookingSucceededEmailHtml, safeHtmlData)
                    : fallback?.Content is { } fallbackBody
                        ? $"<div>{RenderTemplate(fallbackBody, safeHtmlData)}</div>"
                        : "<div>Vé điện tử của bạn</div>";
            }

            var ticketListHtml = data.GetValueOrDefault("TicketListHtml")?.ToString() ?? string.Empty;
            var requiredValues = new[] { "EventName", "ShowName", "OrderCode", "Quantity", "TicketTypeSummary", "TotalAmount", "Currency" }
                .Select(key => data.GetValueOrDefault(key)?.ToString() ?? string.Empty)
                .Where(value => value.Length > 0);
            var missingAttachmentNotice = qrImages.Any(image =>
                !body.Contains(HtmlEncoder.Default.Encode(image.FileName), StringComparison.Ordinal));
            if (string.IsNullOrWhiteSpace(subject))
                subject = NotificationFallbackDefaults.GetFallbackDefinition(templateCode)?.Title is { } fallbackTitle
                    ? RenderTemplate(fallbackTitle, data)
                    : "Vé điện tử";
            if (requiredValues.Any(value => !body.Contains(HtmlEncoder.Default.Encode(value), StringComparison.Ordinal))
                || missingAttachmentNotice)
            {
                body += BuildRequiredTicketDetails(data, missingAttachmentNotice ? ticketListHtml : string.Empty);
            }

            notification = NotificationEntity.Create(
                notificationId, userId, templateId,
                NotificationContent.CreateForEmail(subject, body),
                NotificationType.Order, data, priority: NotificationPriority.High,
                eventId: eventId);
            _context.Notifications.Add(notification);
            await _context.SaveChangesAsync(cancellationToken);
        }

        var profile = await _context.NotificationUsers
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.Email })
            .SingleOrDefaultAsync(cancellationToken);
        var email = string.IsNullOrWhiteSpace(recipientEmail) ? profile?.Email : recipientEmail.Trim();
        var error = string.IsNullOrWhiteSpace(email)
            ? profile is null ? "RecipientProfileNotSynced" : "RecipientEmailUnavailable"
            : null;
        try
        {
            if (error is not null)
                throw new InvalidOperationException(error);

            // QR images remain attachments, so each image is encoded only once in Brevo's request.
            await _emailService.SendEmailAsync(
                email!, subject, body, qrImages.ToList(), EmailIdempotencyKey.ForNotification(notification.Id),
                cancellationToken);
        }
        catch (Exception ex)
        {
            error = error ?? ex.Message;
            var failedLog = notification.AddLog(
                NotificationChannel.Email, NotificationLogStatus.Failed, errorMessage: error);
            _context.NotificationLogs.Add(failedLog);
            notification.UpdateStatus(NotificationStatus.Failed);
            await _context.SaveChangesAsync(cancellationToken);
            throw new NotificationDeliveryFailedException(
                notification.Id,
                [NotificationChannel.Email],
                new Dictionary<NotificationChannel, string> { [NotificationChannel.Email] = error },
                isPermanent: error == "RecipientEmailUnavailable" || ex is OutboxPermanentException);
        }

        var successLog = notification.AddLog(NotificationChannel.Email, NotificationLogStatus.Success);
        _context.NotificationLogs.Add(successLog);
        notification.UpdateStatus(NotificationStatus.Sent);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<NotificationEntity> RecordSentEmailAsync(
        Guid userId,
        Guid? templateId,
        string subject,
        string body,
        Dictionary<string, object>? data,
        NotificationType type,
        string dedupKey,
        CancellationToken cancellationToken = default)
    {
        var notificationId = NotificationDedupKey.ToNotificationId(dedupKey);
        var existing = await _context.Notifications
            .Include(n => n.Logs)
            .FirstOrDefaultAsync(n => n.Id == notificationId, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var notification = NotificationEntity.Create(
            notificationId, userId, templateId,
            NotificationContent.CreateForEmail(subject, body),
            type, data, priority: NotificationPriority.Normal);
        var successLog = notification.AddLog(
            NotificationChannel.Email, NotificationLogStatus.Success);

        _context.Notifications.Add(notification);
        _context.NotificationLogs.Add(successLog);
        notification.UpdateStatus(NotificationStatus.Sent);
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Recorded sent email {NotificationId} for user {UserId} with dedup key {DedupKey}.",
            notification.Id, userId, dedupKey);
        return notification;
    }

    private static bool IsEventSpecificTemplate(NotificationTemplate? template, Guid eventId) =>
        template?.Scope == NotificationTemplateScope.EventSpecific && template.EventId == eventId;

    private async Task<string?> GetEventBannerUrlAsync(
        Guid eventId,
        Guid mediaId,
        CancellationToken cancellationToken)
    {
        if (_eventBannerUrlReader is null) return null;

        try
        {
            return await _eventBannerUrlReader.GetUrlAsync(eventId, mediaId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex,
                "Could not prepare event banner {MediaId} for ticket email for event {EventId}.",
                mediaId, eventId);
            return null;
        }
    }

    private static string RenderTemplate(string template, Dictionary<string, object> data)
    {
        var result = template;
        foreach (var (key, value) in data)
            result = result.Replace($"{{{{{key}}}}}", value?.ToString() ?? string.Empty, StringComparison.Ordinal);
        return result;
    }

    private static string BuildRequiredTicketDetails(Dictionary<string, object> data, string ticketListHtml)
    {
        string Value(string key) => HtmlEncoder.Default.Encode(data.GetValueOrDefault(key)?.ToString() ?? string.Empty);
        return $"<section><h2>Thông tin vé</h2><p>Sự kiện: {Value("EventName")}</p>"
            + $"<p>Suất diễn: {Value("ShowName")}</p><p>Mã order: {Value("OrderCode")}</p>"
            + $"<p>Địa điểm: {Value("VenueName")} · {Value("VenueAddress")}</p>"
            + $"<p>Số lượng: {Value("Quantity")} vé ({Value("TicketTypeSummary")})</p>"
            + $"<p>Tổng tiền: {Value("TotalAmount")} {Value("Currency")}</p>"
            + ticketListHtml + "</section>";
    }

    /// <summary>
    /// Tải lại thông báo đã tồn tại (kèm log kênh) để retry chỉ gửi lại phần chưa thành công.
    /// Trả null nếu chưa có — đó là lần gọi đầu tiên.
    /// </summary>
    private async Task<NotificationEntity?> LoadForRetryAsync(Guid notificationId, CancellationToken cancellationToken = default)
    {
        var existing = await _context.Notifications
            .Include(n => n.Logs)
            .FirstOrDefaultAsync(n => n.Id == notificationId, cancellationToken);

        if (existing is not null)
        {
            _logger.LogInformation(
                "Retrying failed channels of existing notification {NotificationId}.", notificationId);
        }

        return existing;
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
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal)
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
            clonedData[ScheduledNotification.KeyActionCode] = actionCode;
        }

        if (payload != null)
        {
            clonedData[ScheduledNotification.KeyPayload] = payload;
        }

        if (attachments is { Count: > 0 })
        {
            clonedData[ScheduledNotification.KeyAttachments] = attachments
                .Select(a => new { a.FileName, a.FilePath, a.ContentType, a.FileSize })
                .ToList();
        }

        if (priority != NotificationPriority.Normal)
        {
            clonedData[ScheduledNotification.KeyPriority] = (int)priority;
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

    /// <summary>
    /// Gửi thông báo đã lên lịch bằng snapshot content (không render lại).
    /// Worker gọi khi đến hạn; đánh dấu Sent khi thành công.
    /// </summary>
    public async Task<NotificationEntity> SendScheduledNotificationAsync(ScheduledNotification scheduled)
    {
        // Worker đã claim lịch (Pending -> Processing) trước khi gọi. Chỉ nhận Pending
        // hoặc Processing: nhận thêm trạng thái khác nghĩa là có worker khác đã xử lý.
        if (scheduled.Status is not (ScheduledNotificationStatus.Pending or ScheduledNotificationStatus.Processing))
        {
            throw new DomainException(
                BusinessErrorCodes.Conflict,
                "Scheduled notification is not pending.");
        }

        if (!IsReadyToSend(scheduled, _dateTime.UtcNow))
        {
            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                "Scheduled notification is not due yet.");
        }

        var template = await _templateService.GetByIdAsync(scheduled.TemplateId);
        var channels = await ResolveDeliveryChannelsAsync(scheduled.UserId, template, scheduled.Type);

        // Khôi phục đúng những gì yêu cầu ban đầu đã yêu cầu. Trước đây lịch chỉ nhét
        // action/payload/attachment vào Data rồi bỏ qua khi gửi, và priority luôn rơi
        // về Normal — người dùng nhận thông báo không đúng hành vi đã đặt.
        scheduled.TryGetOriginalRequest(
            out var actionCode, out var payload, out var attachments, out var priority);

        var notificationId = NotificationDedupKey.ToNotificationId($"scheduled:{scheduled.Id:D}");
        var existing = await _context.Notifications
            .Include(n => n.Logs)
            .FirstOrDefaultAsync(n => n.Id == notificationId);

        if (existing is not null)
        {
            await DispatchAsync(existing, channels);
            scheduled.MarkAsSent();
            await _context.SaveChangesAsync();
            return existing;
        }

        var notification = NotificationEntity.Create(
            notificationId,
            scheduled.UserId,
            scheduled.TemplateId,
            // Bản sao, không dùng chung instance với lịch — xem NotificationContent.Copy().
            scheduled.Content.Copy(),
            scheduled.Type,
            PublicData(scheduled.Data),
            actionCode,
            payload,
            attachments,
            priority,
            _dateTime.UtcNow.AddHours(72));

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

    /// <summary>
    /// Lịch chỉ được gửi khi đã tới giờ VÀ không còn đang chờ backoff từ lần thử trước.
    /// Không phụ thuộc Status vì worker đã claim sang <c>Processing</c> trước khi gọi.
    /// </summary>
    private static bool IsReadyToSend(ScheduledNotification scheduled, DateTime nowUtc)
        => scheduled.ScheduledAt <= nowUtc
           && (scheduled.NextAttemptAtUtc() is not { } next || next <= nowUtc);

    /// <summary>
    /// Bỏ các khoá nội bộ (dùng để dựng lại yêu cầu) khỏi Data trước khi lưu vào
    /// <c>Notifications</c>, để dữ liệu thông báo không lẫn thuật toán lịch gửi.
    /// </summary>
    private static Dictionary<string, object> PublicData(Dictionary<string, object> data)
    {
        static bool IsInternal(string key)
            => key is ScheduledNotification.KeyActionCode
                or ScheduledNotification.KeyPayload
                or ScheduledNotification.KeyAttachments
                or ScheduledNotification.KeyPriority
                or ScheduledNotification.KeyRetryCount
                or ScheduledNotification.KeyNextAttemptAt;

        return data.Where(kv => !IsInternal(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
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

    public async Task<ScheduledNotificationCancellationResult> CancelScheduledNotificationAsync(
        Guid scheduleId, Guid userId)
    {
        var now = _dateTime.UtcNow;
        if (!_context.Database.IsRelational())
        {
            var scheduled = await _context.ScheduledNotifications
                .FirstOrDefaultAsync(s => s.Id == scheduleId && s.UserId == userId);
            if (scheduled is null)
            {
                return ScheduledNotificationCancellationResult.NotFound;
            }

            if (!scheduled.Cancel(now))
            {
                return ScheduledNotificationCancellationResult.NotPending;
            }

            await _context.SaveChangesAsync();
            return ScheduledNotificationCancellationResult.Cancelled;
        }

        var updated = await _context.ScheduledNotifications
            .Where(s => s.Id == scheduleId
                        && s.UserId == userId
                        && s.Status == ScheduledNotificationStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.Status, ScheduledNotificationStatus.Cancelled)
                .SetProperty(s => s.CancelledAt, now)
                .SetProperty(s => s.UpdatedAt, now));

        if (updated == 0)
        {
            var exists = await _context.ScheduledNotifications
                .AnyAsync(s => s.Id == scheduleId && s.UserId == userId);
            return exists
                ? ScheduledNotificationCancellationResult.NotPending
                : ScheduledNotificationCancellationResult.NotFound;
        }

        _logger.LogInformation(
            "Cancelled scheduled notification {ScheduleId} for user {UserId}",
            scheduleId, userId);

        return ScheduledNotificationCancellationResult.Cancelled;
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

    /// <summary>
    /// Gửi thông báo qua từng kênh, ghi log kết quả từng kênh.
    ///
    /// <para><b>Phân biệt "hỏng" và "bỏ qua có chủ ý".</b> Kênh không có dữ liệu người nhận
    /// (thiếu email/số điện thoại, không có token thiết bị) trả false và được ghi log
    /// <c>Skipped</c> — không phải lỗi. Chỉ provider NÉM exception mới được coi là hỏng và
    /// làm hỏng cả lần gửi, để tầng trên retry đúng thứ đáng retry.</para>
    ///
    /// <exception cref="NotificationDeliveryFailedException">
    /// Có ít nhất một kênh hỏng. Thông báo và log đã được commit trước khi ném, nên lần retry
    /// với cùng <c>dedupKey</c> sẽ chỉ gửi lại những kênh chưa có log <c>Success</c>.
    /// </exception>
    /// </summary>
    private async Task DispatchAsync(
        NotificationEntity notification,
        IReadOnlyList<NotificationChannel> channels,
        CancellationToken cancellationToken = default)
    {
        var failures = new Dictionary<NotificationChannel, string>();
        var newLogs = new List<NotificationLog>();
        var allFailuresPermanent = true;

        foreach (var channel in channels)
        {
            // Idempotency: kênh đã gửi thành công không gửi lại, kể cả khi lần retry
            // của cùng một thông báo chạy lại qua toàn bộ danh sách kênh.
            if (notification.HasSuccessfulLogForChannel(channel))
            {
                continue;
            }

            try
            {
                var dispatched = await DispatchChannelAsync(notification, channel, cancellationToken);
                newLogs.Add(notification.AddLog(
                    channel,
                    dispatched ? NotificationLogStatus.Success : NotificationLogStatus.Skipped));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to dispatch channel {Channel} for notification {NotificationId}",
                    channel, notification.Id);
                var successfulDeviceIds = ex is FcmDeliveryException fcmFailure
                    ? fcmFailure.SuccessfulDeviceTokenIds
                    : IsFcmChannel(channel)
                        ? GetPreviouslySuccessfulDeviceTokenIds(notification, channel)
                        : null;
                newLogs.Add(notification.AddLog(
                    channel,
                    NotificationLogStatus.Failed,
                    ex.Message,
                    responsePayload: successfulDeviceIds));
                failures[channel] = ex.Message;
                allFailuresPermanent &= ex is OutboxPermanentException
                    || ex is IOutboxFailureClassification { IsPermanent: true };
            }
        }

        // Add tường minh: log có khóa do code sinh nên EF coi là entity đã tồn tại và phát
        // UPDATE thay vì INSERT, khiến lần gửi hỏng bằng lỗi concurrency. Chỉ thêm những
        // bản ghi vừa tạo — log đã lưu từ lần trước không được chèn lại.
        _context.NotificationLogs.AddRange(newLogs);

        // Trạng thái tổng thể ghi CÙNG một lần lưu với log kênh, để không có khoảng
        // thời gian nào thông báo đã lưu nhưng trạng thái chưa khớp với log của nó.
        notification.UpdateStatus(
            failures.Count > 0 ? NotificationStatus.Failed : NotificationStatus.Sent);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // Unique partial index (NotificationId, Channel) — instance khác đã gửi.
            _logger.LogWarning(ex,
                "Duplicate dispatch detected for notification {NotificationId}; skipping log save.",
                notification.Id);
        }

        if (failures.Count > 0)
        {
            throw new NotificationDeliveryFailedException(
                notification.Id, failures.Keys.ToList(), failures, allFailuresPermanent);
        }
    }

    private async Task<bool> DispatchChannelAsync(
        NotificationEntity notification,
        NotificationChannel channel,
        CancellationToken cancellationToken = default)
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
                    notification.GetContent(NotificationChannel.Email),
                    idempotencyKey: EmailIdempotencyKey.ForNotification(notification.Id),
                    cancellationToken: cancellationToken);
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

                var devices = await _context.UserDeviceTokens
                    .Where(t => t.UserId == notification.UserId
                                && t.IsActive
                                && t.DeviceType == deviceType)
                    .ToListAsync();

                var successfulDeviceIds = GetPreviouslySuccessfulDeviceTokenIds(notification, channel);
                var pendingDevices = devices
                    .Where(device => !successfulDeviceIds.Contains(device.Id))
                    .ToList();

                if (pendingDevices.Count == 0)
                {
                    return successfulDeviceIds.Count > 0;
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

                PushNotificationResult result;
                try
                {
                    result = await _pushService.SendAsync(
                        pendingDevices.Select(device => device.Token).ToList(),
                        notification.GetTitle(channel),
                        notification.GetContent(channel),
                        data,
                        notification.Priority,
                        ttlHours: 72,
                        collapseKey: notification.Id.ToString("n"));
                }
                catch (Exception ex)
                {
                    throw new FcmDeliveryException(
                        ex.Message, successfulDeviceIds, ex);
                }

                var successfulTokens = result.SuccessfulTokens.ToHashSet(StringComparer.Ordinal);
                successfulDeviceIds.UnionWith(pendingDevices
                    .Where(device => successfulTokens.Contains(device.Token))
                    .Select(device => device.Id));

                if (result.InvalidTokens.Count > 0)
                {
                    try
                    {
                        await DeactivateInvalidTokensAsync(result.InvalidTokens);
                    }
                    catch (Exception ex)
                    {
                        throw new FcmDeliveryException(ex.Message, successfulDeviceIds, ex);
                    }
                }

                if (result.FailureCount > result.InvalidTokens.Count)
                {
                    throw new FcmDeliveryException(
                        $"FCM delivery failed for {result.FailureCount - result.InvalidTokens.Count} token(s).",
                        successfulDeviceIds);
                }

                return successfulDeviceIds.Count > 0;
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

    private static bool IsFcmChannel(NotificationChannel channel)
        => channel is NotificationChannel.FcmApp or NotificationChannel.FcmWeb;

    private static HashSet<Guid> GetPreviouslySuccessfulDeviceTokenIds(
        NotificationEntity notification,
        NotificationChannel channel)
    {
        var successfulIds = new HashSet<Guid>();
        foreach (var response in notification.Logs
                     .Where(log => log.Channel == channel && log.Status == NotificationLogStatus.Failed)
                     .Select(log => log.ResponsePayload))
        {
            if (string.IsNullOrWhiteSpace(response))
            {
                continue;
            }

            try
            {
                successfulIds.UnionWith(JsonSerializer.Deserialize<List<Guid>>(response) ?? []);
            }
            catch (JsonException)
            {
                // Older log formats may not contain per-token delivery state.
            }
        }

        return successfulIds;
    }

    private sealed class FcmDeliveryException(
        string message,
        HashSet<Guid> successfulDeviceTokenIds,
        Exception? innerException = null) : Exception(message, innerException)
    {
        public HashSet<Guid> SuccessfulDeviceTokenIds { get; } = successfulDeviceTokenIds;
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
