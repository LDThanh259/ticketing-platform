using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// API nội bộ để gửi thông báo real-time tới một user (backend-to-backend).
/// </summary>
[ApiController]
[Authorize]
[Route("api/internal/signalr")]
public class SignalRInternalController : ControllerBase
{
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
        _logger.LogInformation(
            "Received internal request to send SignalR notification to User {UserId}",
            request.UserId);

        await _signalRService.SendNotificationToUserAsync(request.UserId, request.Payload);
        return Ok(ApiResponse<bool>.Ok(true));
    }
}

public record InternalNotificationRequest(Guid UserId, object Payload);
