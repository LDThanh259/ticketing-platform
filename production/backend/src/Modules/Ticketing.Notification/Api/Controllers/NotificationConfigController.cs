using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Auth;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// Cấu hình template thông báo theo phạm vi: system / event-default / event-specific.
///
/// <para><b>Vì sao tự kiểm quyền thay vì chỉ dùng <c>[RequirePermission]</c>.</b> Handler đọc
/// <c>GetMetadata&lt;RequirePermissionAttribute&gt;()</c> — CHỈ attribute đầu tiên — nên một
/// endpoint chưa biết trước người gọi sẽ quản lý phạm vi nào không thể gắn attribute.
/// Mỗi scope ở đây có một permission riêng, nên controller hỏi
/// <see cref="IAuthorizationDecisionService"/> theo đúng phạm vi rồi mới đọc/ghi.</para>
///
/// <para><b>Ẩn nút ở frontend không phải kiểm soát truy cập.</b> Mọi endpoint ở đây đều trả
/// 403 khi thiếu quyền hoặc ngoài phạm vi event.</para>
/// </summary>
[ApiController]
[Authorize]
[Route("api/notification-config")]
public class NotificationConfigController : ControllerBase
{
    private readonly INotificationConfigService _config;
    private readonly IAuthorizationDecisionService _permissions;
    private readonly ICatalogEventReader _events;
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<NotificationConfigController> _logger;

    public NotificationConfigController(
        INotificationConfigService config,
        IAuthorizationDecisionService permissions,
        ICatalogEventReader events,
        ICurrentUserContext currentUser,
        ILogger<NotificationConfigController> logger)
    {
        _config = config;
        _permissions = permissions;
        _events = events;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// Danh sách notification key theo nhóm kèm tập biến hợp lệ và quyền người gọi.
    /// Chỉ trả nhóm hệ thống khi người gọi có quyền system; nhóm event cần quyền mặc định
    /// hoặc quyền event của ban tổ chức.
    /// </summary>
    [HttpGet("keys")]
    public async Task<ActionResult<ApiResponse<object>>> GetKeys(CancellationToken ct)
    {
        var capabilities = await ResolveCapabilitiesAsync(ct);
        if (!capabilities.CanManageSystem && !capabilities.CanManageEventDefaults && !capabilities.CanManageEvent)
        {
            return Forbid();
        }

        var groups = _config.GetKeyGroups()
            .Where(group => group.Group switch
            {
                "system" => capabilities.CanManageSystem,
                "event" => capabilities.CanManageEventDefaults || capabilities.CanManageEvent,
                _ => false,
            })
            .ToList();

        return Ok(ApiResponse<object>.Ok(new
        {
            groups,
            capabilities,
        }));
    }

    /// <summary>
    /// Event mà người gọi được phép cấu hình — ban tổ chức phải chọn event trước khi sửa.
    /// </summary>
    [HttpGet("events")]
    public async Task<ActionResult<ApiResponse<List<NotificationConfigEventDto>>>> GetEvents(CancellationToken ct)
    {
        var capabilities = await ResolveCapabilitiesAsync(ct);
        if (!capabilities.CanManageEvent)
        {
            return Forbid();
        }

        var organizationId = CurrentOrganizationId();
        var events = await _events.ListByOrganizationAsync(organizationId, ct);

        return Ok(ApiResponse<List<NotificationConfigEventDto>>.Ok(
            events.Select(e => new NotificationConfigEventDto(e.EventId, e.Title)).ToList()));
    }

    /// <summary>Cấu hình của một key trong phạm vi đang chọn, kèm nguồn đang có hiệu lực.</summary>
    [HttpGet("config")]
    public async Task<ActionResult<ApiResponse<NotificationConfigDto>>> GetConfig(
        [FromQuery] string key,
        [FromQuery] NotificationTemplateScope scope,
        [FromQuery] Guid? eventId,
        CancellationToken ct)
    {
        var canManage = await EnsureScopeAllowedAsync(scope, eventId, ct);
        var result = await _config.GetConfigAsync(key, scope, eventId, canManage, ct);
        return Ok(ApiResponse<NotificationConfigDto>.Ok(result));
    }

    /// <summary>Lưu cấu hình cho (key, phạm vi, event).</summary>
    [HttpPut("config")]
    public async Task<ActionResult<ApiResponse<NotificationConfigDto>>> SaveConfig(
        [FromBody] SaveNotificationConfigRequest request, CancellationToken ct)
    {
        var scope = (NotificationTemplateScope)request.Scope;
        var canManage = await EnsureScopeAllowedAsync(scope, request.EventId, ct);
        var result = await _config.SaveAsync(request, canManage, ct);

        _logger.LogInformation(
            "Notification config saved: key {Key} scope {Scope} event {EventId} by {UserId}",
            request.Key, scope, request.EventId, _currentUser.UserId);

        return Ok(ApiResponse<NotificationConfigDto>.Ok(result, "Cấu hình đã lưu"));
    }

    /// <summary>Xem trước nội dung sẽ gửi, render từ tập biến hợp lệ của key.</summary>
    [HttpPost("config/preview")]
    public async Task<ActionResult<ApiResponse<NotificationConfigPreviewDto>>> Preview(
        [FromBody] PreviewNotificationConfigRequest request, CancellationToken ct)
    {
        var scope = (NotificationTemplateScope)request.Scope;
        await EnsureScopeAllowedAsync(scope, request.EventId, ct);
        var result = await _config.PreviewAsync(request, ct);
        return Ok(ApiResponse<NotificationConfigPreviewDto>.Ok(result));
    }

    // ------------------------------------------------------------------
    // Authorization
    // ------------------------------------------------------------------

    private async Task<NotificationConfigCapabilitiesDto> ResolveCapabilitiesAsync(CancellationToken ct)
    {
        var userId = CurrentUserId();

        // Quyền global của admin CHỈ hợp lệ khi request không mang X-Organization-Id:
        // AuthorizationDecisionService từ chối global-scope khi có orgId trong request.
        // Vì vậy hỏi hai quyền admin với orgId = null, đúng cách chúng được seed.
        var canManageSystem = await _permissions.HasPermissionAsync(
            userId, NotificationPermissions.SystemTemplates, orgId: null, ct);

        var canManageEventDefaults = await _permissions.HasPermissionAsync(
            userId, NotificationPermissions.EventDefaultTemplates, orgId: null, ct);

        var orgId = OrganizationContext.TryRead(HttpContext);
        var canManageEvent = orgId is not null && await _permissions.HasPermissionAsync(
            userId, NotificationPermissions.EventTemplates, orgId, ct);

        return new NotificationConfigCapabilitiesDto(
            canManageSystem, canManageEventDefaults, canManageEvent);
    }

    /// <summary>
    /// Kiểm quyền cho phạm vi đang truy cập; trả về <c>false</c> khi người gọi chỉ được ĐỌC
    /// (đọc vẫn qua, nhưng UI ở trạng thái chỉ đọc).
    /// </summary>
    private async Task<bool> EnsureScopeAllowedAsync(
        NotificationTemplateScope scope, Guid? eventId, CancellationToken ct)
    {
        var capabilities = await ResolveCapabilitiesAsync(ct);

        var allowed = scope switch
        {
            NotificationTemplateScope.System => capabilities.CanManageSystem,
            NotificationTemplateScope.EventDefault => capabilities.CanManageEventDefaults,
            NotificationTemplateScope.EventSpecific => capabilities.CanManageEvent,
            _ => false,
        };

        if (!allowed)
        {
            _logger.LogWarning(
                "Notification config denied: user {UserId} lacks permission for scope {Scope}",
                _currentUser.UserId, scope);
            throw new ForbiddenException(
                BusinessErrorCodes.Forbidden,
                "Bạn không có quyền truy cập cấu hình thông báo của phạm vi này.");
        }

        // Phạm vi event: có quyền org-scoped chưa đủ — phải thuộc đúng tổ chức sở hữu event.
        // Nếu chỉ so với header thì người gọi gõ X-Organization-Id của tổ chức mình rồi trỏ
        // tới event của tổ chức khác vẫn lọt.
        if (scope == NotificationTemplateScope.EventSpecific)
        {
            var requestedEventId = eventId ?? throw new ValidationException(
                BusinessErrorCodes.ValidationError, "Phạm vi sự kiện cần có eventId.");

            var organizationId = CurrentOrganizationId();
            var target = await _events.GetByEventAsync(requestedEventId, ct);

            if (target is null || target.OrganizationId != organizationId)
            {
                _logger.LogWarning(
                    "Notification config denied: user {UserId} org {OrgId} tried event {EventId} outside scope",
                    _currentUser.UserId, organizationId, requestedEventId);
                throw new ForbiddenException(
                    BusinessErrorCodes.Forbidden,
                    "Sự kiện không thuộc phạm vi bạn được phép quản lý.");
            }
        }

        return true;
    }

    private Guid CurrentUserId() =>
        _currentUser.UserId
        ?? throw new UnauthorizedException(
            BusinessErrorCodes.Unauthorized, "Không xác định được người gọi.");

    private Guid CurrentOrganizationId() =>
        OrganizationContext.TryRead(HttpContext)
        ?? throw new ForbiddenException(
            BusinessErrorCodes.Forbidden,
            "Thiếu X-Organization-Id — không xác định được tổ chức đang hành động.");
}

public sealed record NotificationConfigEventDto(Guid EventId, string Title);
