using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Api.DTOs;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// Quản lý device token (FCM) của user đang đăng nhập.
/// </summary>
[ApiController]
[Authorize]
[Route("api/device-tokens")]
public class DeviceTokensController : ControllerBase
{
    private readonly INotificationDbContext _context;
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<DeviceTokensController> _logger;

    public DeviceTokensController(
        INotificationDbContext context,
        ICurrentUserContext currentUser,
        ILogger<DeviceTokensController> logger)
    {
        _context = context;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// Đăng ký hoặc cập nhật device token. UserId lấy từ claims.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<bool>>> RegisterToken([FromBody] RegisterDeviceTokenRequest request)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var userId = _currentUser.UserId.Value;

        var existingToken = await _context.UserDeviceTokens
            .FirstOrDefaultAsync(t => t.Token == request.Token);

        if (existingToken != null)
        {
            // Token đã tồn tại: cập nhật user sở hữu + kích hoạt lại nếu cần.
            existingToken.UpdateLastUsed();
            if (!existingToken.IsActive)
            {
                existingToken.Reactivate();
            }
        }
        else
        {
            _context.UserDeviceTokens.Add(UserDeviceToken.Create(
                userId,
                request.Token,
                request.DeviceType,
                request.Platform,
                request.AppVersion));
        }

        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Registered device token for user {UserId}, device type {DeviceType}",
            userId, request.DeviceType);

        return Ok(ApiResponse<bool>.Ok(true, "Device token registered"));
    }

    /// <summary>
    /// Vô hiệu hóa device token (chỉ token của user hiện tại).
    /// </summary>
    [HttpDelete("{token}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeactivateToken(string token)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var deviceToken = await _context.UserDeviceTokens
            .FirstOrDefaultAsync(t => t.Token == token && t.UserId == _currentUser.UserId.Value);

        if (deviceToken == null)
        {
            return NotFound();
        }

        deviceToken.Deactivate();
        await _context.SaveChangesAsync();

        _logger.LogInformation("Deactivated device token {Token}", token);
        return Ok(ApiResponse<bool>.Ok(true, "Device token deactivated"));
    }

    /// <summary>
    /// Danh sách token đang active của user hiện tại.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<object>>>> GetUserTokens()
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var userId = _currentUser.UserId.Value;

        var tokens = await _context.UserDeviceTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId && t.IsActive)
            .Select(t => new
            {
                t.Id,
                t.Token,
                t.DeviceType,
                t.Platform,
                t.AppVersion,
                t.LastUsedAt
            })
            .ToListAsync();

        return Ok(ApiResponse<List<object>>.Ok(tokens.Cast<object>().ToList()));
    }
}
