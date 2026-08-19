using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Service render nội dung thông báo từ template. Template syntax: {{key}}.
/// </summary>
public interface ITemplateRenderingService
{
    Task<NotificationContent> RenderAsync(NotificationTemplate template, Dictionary<string, object> data);
}
