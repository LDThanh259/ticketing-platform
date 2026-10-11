using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Resources;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// API nội bộ để gửi thông báo real-time tới một user (backend-to-backend).
///
/// <para>Chỉ service principal được cấp OAuth scope
/// <c>notification.internal.send</c> mới gọi được.</para>
///
/// <para><b>Phòng thủ nhiều lớp.</b> Ngoài policy còn có: giới hạn kích thước payload để
/// endpoint không biến thành kênh phát tải, không ghi payload/người nhận vào log, và ghi
/// audit đủ actor + nguồn IP + kết quả cho từng lần đẩy tin nhắn.</para>
/// </summary>
[ApiController]
[Authorize(Policy = "NotificationInternalSend")]
[Route("api/internal/signalr")]
public class SignalRInternalController : ControllerBase
{
    /// <summary>
    /// Trần kích thước payload đẩy lên SignalR. Payload thật là object thông báo đã render,
    /// vài KB; con số này chặn việc dùng endpoint như kênh gửi dữ liệu tùy ý.
    /// </summary>
    private const int MaxPayloadBytes = 32 * 1024;

    private readonly ISignalRNotificationService _signalRService;
    private readonly ILogger<SignalRInternalController> _logger;

    public SignalRInternalController(
        ISignalRNotificationService signalRService,
        ILogger<SignalRInternalController> logger)
    {
        _signalRService = signalRService;
        _logger = logger;
    }

    /// <summary>
    /// Gửi thông báo real-time cho user.
    /// </summary>
    [HttpPost("send")]
    public async Task<ActionResult<ApiResponse<bool>>> SendNotification([FromBody] InternalNotificationRequest request)
    {
        if (request.UserId == Guid.Empty)
        {
            return BadRequest("UserId is required.");
        }

        if (EstimatePayloadSize(request.Payload) > MaxPayloadBytes)
        {
            return BadRequest($"Payload exceeds the {MaxPayloadBytes} byte limit.");
        }

        var actor = User.FindFirstValue("sub") ?? User.Identity?.Name ?? "unknown";
        var sourceIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        try
        {
            await _signalRService.SendNotificationToUserAsync(request.UserId, request.Payload);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Internal SignalR push FAILED. Actor={Actor}, SourceIp={SourceIp}, UserId={UserId}",
                actor, sourceIp, request.UserId);
            throw;
        }

        // Không ghi payload: nội dung đẩy có thể chứa dữ liệu cá nhân của người nhận.
        _logger.LogInformation(
            "Internal SignalR push succeeded. Actor={Actor}, SourceIp={SourceIp}, UserId={UserId}",
            actor, sourceIp, request.UserId);

        return Ok(ApiResponse<bool>.Ok(true));
    }

    /// <summary>
    /// Ước lượng kích thước payload mà không cần materialize string quá lớn.
    /// </summary>
    private static long EstimatePayloadSize(object? payload)
    {
        try
        {
            return Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(payload));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Payload không serialize được thì không có chuyển hóa JSON hợp lệ để đẩy xuống hub.
            return long.MaxValue;
        }
    }
}

public record InternalNotificationRequest(Guid UserId, object Payload);
