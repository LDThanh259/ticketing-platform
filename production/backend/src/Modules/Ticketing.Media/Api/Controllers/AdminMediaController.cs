using Ticketing.Media.Api.DTOs;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Enums;
using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Media.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/admin/media")]
public class AdminMediaController : ControllerBase
{
    private readonly IMediaRepository _mediaRepository;
    private readonly ICurrentUserContext _currentUser;
    private readonly IOrgPermissionEvaluator _permissions;
    private readonly ILogger<AdminMediaController> _logger;

    public AdminMediaController(
        IMediaRepository mediaRepository,
        ILogger<AdminMediaController> logger,
        ICurrentUserContext currentUser,
        IOrgPermissionEvaluator permissions)
    {
        _mediaRepository = mediaRepository;
        _logger = logger;
        _currentUser = currentUser;
        _permissions = permissions;
    }

    /// <summary>
    /// GET /api/admin/media?page=1&size=20&amp;module=Catalog&amp;status=Ready
    ///
    /// <para><b>Phạm vi theo tổ chức, không phải toàn cục.</b> Endpoint này trước đây gọi
    /// <c>ICurrentUserContext.HasPermission</c> — đọc claim <c>permissions</c> mà token không
    /// bao giờ phát hành, nên <b>luôn</b> trả 403: không ai dùng được, kể cả admin hợp lệ.
    /// Nay hỏi Identity theo (userId, orgId). Hệ quả có chủ ý: danh sách chỉ gồm asset của
    /// tổ chức trong header, và thiếu header thì 403 chứ không mặc định là toàn cục — mặc
    /// định toàn cục sẽ biến một quyền org-scoped thành đọc mọi tổ chức.</para>
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<MediaAssetResponse>>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string? module = null,
        [FromQuery] string? status = null)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is not Guid actor)
            return ApiProblem.Result(HttpContext, 401, BusinessErrorCodes.Unauthorized);
        if (OrganizationContext.TryRead(HttpContext) is not Guid organizationId)
            return ApiProblem.Result(HttpContext, 403, BusinessErrorCodes.Forbidden);
        if (!await _permissions.HasPermissionAsync(
                actor, MediaPermissions.ReadOrg, organizationId, HttpContext.RequestAborted)
            && !await _permissions.HasPermissionAsync(
                actor, MediaPermissions.ReadGlobal, organizationId, HttpContext.RequestAborted))
            return ApiProblem.Result(HttpContext, 403, BusinessErrorCodes.Forbidden);
        if (page < 1 || size < 1 || size > 100)
            return ApiProblem.Result(HttpContext, 400, BusinessErrorCodes.ValidationError);
        // Admin list — có thể mở rộng thêm filter sorting.
        var assets = await _mediaRepository.GetAllAsync(
            page, size, module, status, organizationId, HttpContext.RequestAborted);
        var result = new PagedResult<MediaAssetResponse>(
            assets.Items.Select(MediaAssetResponse.From).ToList(),
            assets.TotalCount,
            page,
            size);
        return Ok(ApiResponse<PagedResult<MediaAssetResponse>>.Ok(result));
    }
}
