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
    /// Vô hiệu hóa device token (chỉ thiết bị thuộc user hiện tại).
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeactivateToken(Guid id)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var deviceToken = await _context.UserDeviceTokens
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == _currentUser.UserId.Value);

        if (deviceToken == null)
        {
            return NotFound();
        }

        deviceToken.Deactivate();
        await _context.SaveChangesAsync();

        // Không ghi token thô: đây là bí mật đẩy tới thiết bị của người dùng, đọc được từ log
        // là đọc được khả năng gửi thông báo tới thiết bị đó.
        _logger.LogInformation(
            "Deactivated device token {TokenId} for user {UserId}", deviceToken.Id, _currentUser.UserId);
        return Ok(ApiResponse<bool>.Ok(true, "Device token deactivated"));
    }

    /// <summary>
    /// Danh sách token đang active của user hiện tại.
    ///
    /// <para><b>Vì sao không trả token thô.</b> Token FCM là bí mật đẩy tới thiết bị: đọc được
    /// token là gửi được thông báo tới thiết bị đó. Trả về chỉ cần đủ để client đối soát và quản
    /// lý danh sách thiết bị của chính mình (id, loại, nền tảng, phiên bản, lần dùng cuối).</para>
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
            .ToListAsync();

        // Mask ở tầng ứng dụng: đây là hàm C# thuần, không dịch được xuống SQL.
        var result = tokens.Select(t => (object)new
        {
            t.Id,
            TokenHint = Mask(t.Token),
            t.DeviceType,
            t.Platform,
            t.AppVersion,
            t.LastUsedAt
        }).ToList();

        return Ok(ApiResponse<List<object>>.Ok(result));
    }

    /// <summary>
    /// Thu gọn token thành dạng gợi nhớ (4 ký tự đầu + 4 ký tự cuối) đủ để nhận diện mà
    /// không cấu thành bí mật đẩy.
    /// </summary>
    private static string Mask(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length <= 12)
        {
            return "****";
        }

        return $"{token[..4]}****{token[^4..]}";
    }
}
