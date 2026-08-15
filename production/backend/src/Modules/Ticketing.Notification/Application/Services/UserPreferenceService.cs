using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Implementation của IUserPreferenceService.
/// Unique index (UserId, NotificationType) là guard chống tạo trùng khi concurrent.
/// </summary>
public class UserPreferenceService : IUserPreferenceService
{
    private readonly INotificationDbContext _context;
    private readonly ILogger<UserPreferenceService> _logger;

    public UserPreferenceService(INotificationDbContext context, ILogger<UserPreferenceService> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Lấy preference của user; nếu chưa có sẽ tạo mặc định (bật tất cả).
    /// </summary>
    public async Task<UserNotificationPreference> GetPreferenceAsync(Guid userId, NotificationType type)
    {
        var preference = await _context.UserNotificationPreferences
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId && p.NotificationType == type);

        if (preference != null)
        {
            return preference;
        }

        preference = UserNotificationPreference.Create(userId, type);
        _context.UserNotificationPreferences.Add(preference);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Race: request khác đã tạo preference — đọc lại.
            preference = await _context.UserNotificationPreferences
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId && p.NotificationType == type)
                ?? preference;
        }

        return preference;
    }

    public async Task UpdatePreferenceAsync(
        Guid userId,
        NotificationType type,
        bool? enableApp,
        bool? enableWeb,
        bool? enableEmail)
    {
        var preference = await _context.UserNotificationPreferences
            .FirstOrDefaultAsync(p => p.UserId == userId && p.NotificationType == type);

        if (preference == null)
        {
            preference = UserNotificationPreference.Create(userId, type);
            _context.UserNotificationPreferences.Add(preference);
            await _context.SaveChangesAsync();
        }

        preference.UpdatePreference(enableApp, enableWeb, enableEmail);
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Updated notification preference for user {UserId}, type {Type}",
            userId, type);
    }

    public async Task<bool> IsChannelEnabledAsync(
        Guid userId,
        NotificationType type,
        NotificationChannel channel)
    {
        var preference = await GetPreferenceAsync(userId, type);
        return preference.IsChannelEnabled(channel);
    }
}
