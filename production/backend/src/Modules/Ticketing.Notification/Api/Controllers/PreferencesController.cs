using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Notification.Api.DTOs;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// Quản lý preference nhận thông báo của user đang đăng nhập.
/// </summary>
[ApiController]
[Authorize]
[Route("api/preferences")]
public class PreferencesController : ControllerBase
{
    private readonly IUserPreferenceService _preferenceService;
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<PreferencesController> _logger;

    public PreferencesController(
        IUserPreferenceService preferenceService,
        ICurrentUserContext currentUser,
        ILogger<PreferencesController> logger)
    {
        _preferenceService = preferenceService;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// Cấu hình nhận thông báo của user theo từng loại.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<NotificationPreferenceResponse>>>> GetPreferences()
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var userId = _currentUser.UserId.Value;
        var preferences = new List<NotificationPreferenceResponse>();

        foreach (var type in Enum.GetValues<NotificationType>())
        {
            var pref = await _preferenceService.GetPreferenceAsync(userId, type);
            preferences.Add(new NotificationPreferenceResponse
            {
                NotificationType = type,
                EnableApp = pref.EnableApp,
                EnableWeb = pref.EnableWeb,
                EnableEmail = pref.EnableEmail
            });
        }

        return Ok(ApiResponse<List<NotificationPreferenceResponse>>.Ok(preferences));
    }

    /// <summary>
    /// Cập nhật cấu hình nhận thông báo.
    /// </summary>
    [HttpPut]
    public async Task<ActionResult<ApiResponse<bool>>> UpdatePreference([FromBody] UpdatePreferenceRequest request)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        await _preferenceService.UpdatePreferenceAsync(
            _currentUser.UserId.Value,
            request.NotificationType,
            request.EnableApp,
            request.EnableWeb,
            request.EnableEmail);

        _logger.LogInformation(
            "Updated preference for user {UserId}, type {Type}",
            _currentUser.UserId.Value, request.NotificationType);

        return Ok(ApiResponse<bool>.Ok(true, "Preference updated"));
    }
}
