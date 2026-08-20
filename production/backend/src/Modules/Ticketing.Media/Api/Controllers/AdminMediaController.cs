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
    private readonly ILogger<AdminMediaController> _logger;

    public AdminMediaController(
        IMediaRepository mediaRepository,
        ILogger<AdminMediaController> logger)
    {
        _mediaRepository = mediaRepository;
        _logger = logger;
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