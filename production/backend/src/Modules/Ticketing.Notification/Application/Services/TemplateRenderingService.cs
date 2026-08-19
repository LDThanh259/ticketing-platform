using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Render template bằng cơ chế replace string đơn giản (chỉ hỗ trợ {{key}}).
/// </summary>
public class TemplateRenderingService : ITemplateRenderingService
{
    public Task<NotificationContent> RenderAsync(NotificationTemplate template, Dictionary<string, object> data)
    {
        var version = template.GetCurrentVersion()
            ?? throw new InvalidOperationException($"Template '{template.Code}' has no content version.");

        var notificationContent = NotificationContent.CreateForAllChannels(
            pushTitle: template.IsPushEnabled ? version.RenderField(version.PushTitle, data) : null,
            pushContent: template.IsPushEnabled ? version.RenderField(version.PushContent, data) : null,
            pushImageUrl: template.IsPushEnabled ? version.RenderField(version.PushImageUrl, data) : null,
            emailSubject: template.IsEmailEnabled ? version.RenderField(version.EmailSubject, data) : null,
            emailBody: template.IsEmailEnabled ? version.RenderField(version.EmailHtmlContent, data) : null,
            emailImageUrl: template.IsEmailEnabled ? version.RenderField(version.EmailInlineImageUrl, data) : null,
            smsContent: template.IsSmsEnabled ? version.RenderField(version.SmsTextContent, data) : null);

        return Task.FromResult(notificationContent);
    }
}
