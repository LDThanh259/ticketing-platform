using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Notification.Api.DTOs;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// Quản lý thông báo của user đang đăng nhập. UserId lấy từ claims.
/// </summary>
[ApiController]
[Authorize]
[Route("api/notifications")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;
    private readonly INotificationDbContext _context;
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<NotificationsController> _logger;
    private readonly NotificationAdminScopeService _scopeService;

    public NotificationsController(
        INotificationService notificationService,
        INotificationDbContext context,
        ICurrentUserContext currentUser,
        ILogger<NotificationsController> logger,
        NotificationAdminScopeService scopeService)
    {
        _notificationService = notificationService;
        _context = context;
        _currentUser = currentUser;
        _logger = logger;
        _scopeService = scopeService;
    }

    /// <summary>
    /// Tạo và gửi thông báo ngay lập tức.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<NotificationResponse>>> CreateNotification(
        [FromBody] CreateNotificationRequest request)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var attachments = MapAttachments(request.Attachments);

        var notification = await _notificationService.CreateNotificationAsync(
            userId,
            request.TemplateCode,
            request.Data,
            request.Type,
            request.ActionCode,
            request.Payload,
            attachments,
            priority: request.Priority);

        return Ok(ApiResponse<NotificationResponse>.Ok(
            MapToResponse(notification), "Notification created successfully"));
    }

    /// <summary>
    /// Xem trước nội dung template.
    /// </summary>
    [HttpPost("preview")]
    public async Task<ActionResult<ApiResponse<NotificationPreview>>> Preview(
        [FromBody] PreviewNotificationRequest request)
    {
        var preview = await _notificationService.PreviewNotificationAsync(request.TemplateCode, request.Data);
        return Ok(ApiResponse<NotificationPreview>.Ok(preview));
    }

    /// <summary>
    /// Lên lịch gửi thông báo trong tương lai.
    /// </summary>
    [HttpPost("schedule")]
    public async Task<ActionResult<ApiResponse<Guid>>> ScheduleNotification(
        [FromBody] ScheduleNotificationRequest request)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var attachments = MapAttachments(request.Attachments);

        var scheduled = await _notificationService.ScheduleNotificationAsync(
            userId,
            request.TemplateCode,
            request.Data,
            request.Type,
            request.ScheduledAt,
            request.ActionCode,
            request.Payload,
            attachments);

        return Ok(ApiResponse<Guid>.Ok(scheduled.Id, "Notification scheduled successfully"));
    }

    /// <summary>
    /// Hủy lịch gửi thông báo.
    /// </summary>
    [HttpDelete("schedule/{scheduleId:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> CancelScheduled(Guid scheduleId)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await _notificationService.CancelScheduledNotificationAsync(scheduleId, userId);
        if (result == ScheduledNotificationCancellationResult.NotFound)
        {
            return ApiProblem.Result(
                HttpContext, StatusCodes.Status404NotFound,
                BusinessErrorCodes.NotFound, "Scheduled notification not found");
        }

        if (result == ScheduledNotificationCancellationResult.NotPending)
        {
            return ApiProblem.Result(
                HttpContext, StatusCodes.Status409Conflict,
                BusinessErrorCodes.Conflict, "Scheduled notification can no longer be cancelled");
        }

        return Ok(ApiResponse<bool>.Ok(true, "Scheduled notification cancelled"));
    }

    /// <summary>
    /// Danh sách thông báo của user (phân trang).
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationResponse>>>> GetUserNotifications(
        [FromQuery] bool? isRead = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var query = _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (isRead.HasValue)
        {
            query = query.Where(n => n.IsRead == isRead.Value);
        }

        var paging = PageRequest.From(page, pageSize);

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(n => n.CreatedAt)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .ToListAsync();

        return Ok(ApiResponse<PagedResult<NotificationResponse>>.Ok(
            new PagedResult<NotificationResponse>(items.Select(MapToResponse).ToList(),
                totalCount, paging.Page, paging.PageSize)));
    }

    /// <summary>
    /// Đánh dấu thông báo đã đọc.
    /// </summary>
    [HttpPut("{notificationId:guid}/read")]
    public async Task<ActionResult<ApiResponse<bool>>> MarkAsRead(Guid notificationId)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        try
        {
            await _notificationService.MarkAsReadAsync(notificationId, userId);
            return Ok(ApiResponse<bool>.Ok(true, "Notification marked as read"));
        }
        catch (NotFoundException ex)
        {
            return ApiProblem.Result(
                HttpContext, ex.StatusCode, ex.ErrorCode, ex.Message);
        }
    }

    /// <summary>
    /// Thống kê thông báo theo cùng phạm vi với danh sách quản trị (xem
    /// <see cref="NotificationAdminScopeService"/>): toàn hệ thống cho admin,
    /// event thuộc tổ chức cho BTC, còn lại là hộp thư cá nhân.
    /// </summary>
    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<NotificationStatsResponse>>> GetStats(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var (scope, _) = await _scopeService.ResolveAsync(userId, cancellationToken);
        var baseQuery = await _scopeService.GetScopedQueryAsync(userId, cancellationToken);

        var total = await baseQuery.CountAsync();
        var unread = await baseQuery.CountAsync(n => !n.IsRead);
        var sent = await baseQuery.CountAsync(n => n.Status == NotificationStatus.Sent);
        var failed = await baseQuery.CountAsync(n => n.Status == NotificationStatus.Failed);

        var byType = await baseQuery
            .GroupBy(n => n.Type)
            .Select(g => new { Key = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key.ToString(), g => g.Count);

        var byStatus = await baseQuery
            .GroupBy(n => n.Status)
            .Select(g => new { Key = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key.ToString(), g => g.Count);

        var stats = new NotificationStatsResponse
        {
            TotalNotifications = total,
            UnreadCount = unread,
            SentCount = sent,
            FailedCount = failed,
            Scope = scope switch
            {
                NotificationAdminScope.SystemWide => "system",
                NotificationAdminScope.Organization => "organization",
                _ => "personal",
            },
            ByType = byType,
            ByStatus = byStatus
        };

        return Ok(ApiResponse<NotificationStatsResponse>.Ok(stats));
    }

    private bool TryGetUserId(out Guid userId)
    {
        if (_currentUser.UserId.HasValue)
        {
            userId = _currentUser.UserId.Value;
            return true;
        }

        userId = Guid.Empty;
        return false;
    }

    private static List<NotificationAttachment>? MapAttachments(List<NotificationAttachmentDto>? attachments)
        => attachments is { Count: > 0 }
            ? attachments.Select(a => NotificationAttachment.Create(
                Guid.Empty, a.FileName, a.FilePath, a.ContentType, a.FileSize)).ToList()
            : null;

    private static NotificationResponse MapToResponse(NotificationEntity notification)
        => new()
        {
            Id = notification.Id,
            Content = new NotificationContentDto
            {
                PushTitle = notification.Content?.PushTitle,
                PushContent = notification.Content?.PushContent,
                PushImageUrl = notification.Content?.PushImageUrl,
                EmailSubject = notification.Content?.EmailSubject,
                EmailBody = notification.Content?.EmailBody,
                EmailImageUrl = notification.Content?.EmailImageUrl,
                SmsContent = notification.Content?.SmsContent
            },
            Type = notification.Type,
            Status = notification.Status,
            Priority = notification.Priority,
            IsRead = notification.IsRead,
            ReadAt = notification.ReadAt,
            CreatedAt = notification.CreatedAt,
            Data = notification.Data,
            ActionCode = notification.ActionCode,
            Payload = notification.Payload,
            Attachments = notification.Attachments?.Select(a => new NotificationAttachmentDto
            {
                FileName = a.FileName,
                FilePath = a.FilePath,
                ContentType = a.ContentType,
                FileSize = a.FileSize
            }).ToList() ?? new()
        };
}

public class PreviewNotificationRequest
{
    public required string TemplateCode { get; set; }
    public Dictionary<string, object> Data { get; set; } = new();
}
