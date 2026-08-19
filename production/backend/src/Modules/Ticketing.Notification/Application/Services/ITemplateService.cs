using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Service quản lý template.
/// </summary>
public interface ITemplateService
{
    Task<NotificationTemplate?> GetTemplateAsync(string templateCode);
    Task<NotificationTemplate?> GetByIdAsync(Guid templateId);
}
