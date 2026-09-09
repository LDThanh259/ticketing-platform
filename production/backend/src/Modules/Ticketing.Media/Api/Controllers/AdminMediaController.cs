using Ticketing.Media.Api.DTOs;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Enums;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Media.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/admin/media")]
public class AdminMediaController : ControllerBase
{
    private readonly IMediaRepository _mediaRepository;
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<AdminMediaController> _logger;

    public AdminMediaController(
        IMediaRepository mediaRepository,
        ILogger<AdminMediaController> logger,
        ICurrentUserContext currentUser)
    {
        _mediaRepository = mediaRepository;
        _logger = logger;
        _currentUser = currentUser;
    }

    /// <summary>
    /// GET /api/admin/media?page=1&size=20&module=Catalog&status=Ready
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<MediaAssetResponse>>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string? module = null,
        [FromQuery] string? status = null)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null)
            return ApiProblem.Result(HttpContext, 401, BusinessErrorCodes.Unauthorized);
        if (!_currentUser.HasPermission("media.assets.read.global"))
            return ApiProblem.Result(HttpContext, 403, BusinessErrorCodes.Forbidden);
        if (page < 1 || size < 1 || size > 100)
            return ApiProblem.Result(HttpContext, 400, BusinessErrorCodes.ValidationError);
        // Admin list — có thể mở rộng thêm filter sorting.
        var assets = await _mediaRepository.GetAllAsync(page, size, module, status, HttpContext.RequestAborted);
        var result = new PagedResult<MediaAssetResponse>(
            assets.Items.Select(MediaAssetResponse.From).ToList(),
            assets.TotalCount,
            page,
            size);
        return Ok(ApiResponse<PagedResult<MediaAssetResponse>>.Ok(result));
    }
}
