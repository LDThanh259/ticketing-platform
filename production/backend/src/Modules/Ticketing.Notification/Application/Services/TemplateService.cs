using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Implementation của ITemplateService.
/// </summary>
public class TemplateService : ITemplateService
{
    private readonly INotificationDbContext _context;

    public TemplateService(INotificationDbContext context)
    {
        _context = context;
    }

    public Task<NotificationTemplate?> GetTemplateAsync(string templateCode)
        => _context.NotificationTemplates
            .Include(t => t.Versions)
            .FirstOrDefaultAsync(t => t.Code == templateCode && t.IsActive);

    public Task<NotificationTemplate?> GetByIdAsync(Guid templateId)
        => _context.NotificationTemplates
            .Include(t => t.Versions)
            .FirstOrDefaultAsync(t => t.Id == templateId);
}
