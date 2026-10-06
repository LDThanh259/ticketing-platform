using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Api.DTOs;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// Query thông báo của user trực tiếp từ DB (bỏ Elasticsearch/read model).
/// </summary>
[ApiController]
[Authorize]
[Route("api/notifications/query")]
public class NotificationQueryController : ControllerBase
{
    private readonly INotificationDbContext _context;
    private readonly ICurrentUserContext _currentUser;

    public NotificationQueryController(
        INotificationDbContext context,
        ICurrentUserContext currentUser)
    {
        _context = context;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Danh sách thông báo của user với bộ lọc + phân trang.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationQueryItem>>>> GetNotifications(
        [FromQuery] string? search = null,
        [FromQuery] bool? isRead = null,
        [FromQuery] string? type = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var userId = _currentUser.UserId.Value;
        var query = _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search}%";
            query = query.Where(n =>
                EF.Functions.ILike(n.Content.PushTitle ?? string.Empty, pattern)
                || EF.Functions.ILike(n.Content.PushContent ?? string.Empty, pattern));
        }

        if (isRead.HasValue)
        {
            query = query.Where(n => n.IsRead == isRead.Value);
        }

        if (!string.IsNullOrWhiteSpace(type) && Enum.TryParse<NotificationType>(type, true, out var parsedType))
        {
            query = query.Where(n => n.Type == parsedType);
        }

        var totalCount = await query.CountAsync();

        var paging = PageRequest.From(page, pageSize);

        var items = await query
            .OrderByDescending(n => n.CreatedAt)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(n => new NotificationQueryItem
            {
                Id = n.Id,
                Title = n.Content.PushTitle,
                Content = n.Content.PushContent,
                ImageUrl = n.Content.PushImageUrl,
                Type = n.Type,
                Status = n.Status,
                IsRead = n.IsRead,
                ActionCode = n.ActionCode,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync();

        return Ok(ApiResponse<PagedResult<NotificationQueryItem>>.Ok(
            new PagedResult<NotificationQueryItem>(items, totalCount, paging.Page, paging.PageSize)));
    }

    /// <summary>
    /// Số thông báo chưa đọc của user.
    /// </summary>
    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<int>>> GetUnreadCount()
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var count = await _context.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == _currentUser.UserId.Value && !n.IsRead);

        return Ok(ApiResponse<int>.Ok(count));
    }
}
