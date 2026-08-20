using Ticketing.Media.Api.DTOs;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Enums;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Media.Api.Controllers;

/// <summary>
/// Direct upload (≤10MB) và Presigned single (10–100MB) flows.
/// </summary>
[ApiController]
[Route("api/media")]
public class MediaController : ControllerBase
{
    private readonly IMediaService _mediaService;
    private readonly IStorageProvider _storageProvider;
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<MediaController> _logger;

    public MediaController(
        IMediaService mediaService,
        IStorageProvider storageProvider,
        ICurrentUserContext currentUser,
        ILogger<MediaController> logger)
    {
        _mediaService = mediaService;
        _storageProvider = storageProvider;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/media — direct upload (multipart/form-data, ≤10MB).
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(10 * 1024 * 1024)] // 10MB
    public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> UploadDirect(
        [FromForm] DirectUploadRequest request)
    {
        if (request.File is null || request.File.Length == 0)
        {
            return BadRequest(ApiResponse<MediaAssetResponse>.Fail(
                BusinessErrorCodes.ValidationError, "File is required."));
        }

        await using var stream = request.File.OpenReadStream();
        var command = new DirectUploadCommand
        {
            OwnerModule = request.OwnerModule,
            OwnerEntityId = request.OwnerEntityId,
            FileName = request.File.FileName,
            ContentType = request.File.ContentType,
            SizeBytes = request.File.Length,
            Content = stream
        };

        var asset = await _mediaService.CreateDirectUploadAsync(command, HttpContext.RequestAborted);
        return Ok(ApiResponse<MediaAssetResponse>.Ok(MediaAssetResponse.From(asset)));
    }

    /// <summary>
    /// POST /api/media/upload-intent — tạo presigned upload URL (10–100MB).
    /// </summary>
    [HttpPost("upload-intent")]
    public async Task<ActionResult<ApiResponse<UploadIntentResponse>>> CreateUploadIntent(
        [FromBody] UploadIntentRequest request)
    {
        var command = new Application.Dtos.UploadIntentCommand
        {
            OwnerModule = request.OwnerModule,
            OwnerEntityId = request.OwnerEntityId,
            FileName = request.FileName,
            ContentType = request.ContentType,
            SizeBytes = request.SizeBytes
        };

        var result = await _mediaService.CreateUploadIntentAsync(command, HttpContext.RequestAborted);
        return Ok(ApiResponse<UploadIntentResponse>.Ok(new UploadIntentResponse
        {
            MediaId = result.MediaId,
            UploadUrl = result.UploadUrl,
            ExpiresAt = result.ExpiresAt,
            Strategy = UploadStrategy.PresignedSingle
        }));
    }

    /// <summary>
    /// POST /api/media/{id}/confirm — xác nhận upload presigned hoàn tất.
    /// </summary>
    [HttpPost("{id:guid}/confirm")]
    public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> ConfirmPresigned(Guid id)
    {
        var asset = await _mediaService.ConfirmPresignedUploadAsync(id, HttpContext.RequestAborted);
        return Ok(ApiResponse<MediaAssetResponse>.Ok(MediaAssetResponse.From(asset)));
    }

    /// <summary>
    /// GET /api/media/{id} — lấy thông tin asset.
    /// </summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> Get(Guid id)
    {
        var asset = await _mediaService.GetAssetAsync(id, HttpContext.RequestAborted);
        if (asset is null)
        {
            return NotFound(ApiResponse<MediaAssetResponse>.Fail(
                BusinessErrorCodes.NotFound, "Media asset not found."));
        }

        return Ok(ApiResponse<MediaAssetResponse>.Ok(MediaAssetResponse.From(asset)));
    }

    /// <summary>
    /// GET /api/media/{id}/download — redirect presigned URL hoặc stream.
    /// </summary>
    [HttpGet("{id:guid}/download")]
    public async Task<ActionResult> Download(Guid id)
    {
        var stream = await _mediaService.OpenAssetStreamAsync(id, HttpContext.RequestAborted);
        if (stream is null)
        {
            return NotFound(ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound));
        }

        var asset = await _mediaService.GetAssetAsync(id, HttpContext.RequestAborted);
        return File(stream, asset?.ContentType ?? "application/octet-stream", asset?.FileName);
    }

    /// <summary>
    /// DELETE /api/media/{id} — soft delete.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(Guid id)
    {
        await _mediaService.DeleteAsync(id, HttpContext.RequestAborted);
        return Ok(ApiResponse<bool>.Ok(true));
    }

    /// <summary>
    /// PUT /api/media/internal-upload/{key} — internal upload endpoint cho Local storage provider.
    /// Client PUT raw bytes vào URL này (presigned URL fallback).
    /// </summary>
    [HttpPut("internal-upload/{**key}")]
    [RequestSizeLimit(100 * 1024 * 1024)] // 100MB
    public async Task<ActionResult> InternalUpload(string key)
    {
        await using var stream = Request.Body;
        await _storageProvider.SaveAsync(key, stream, HttpContext.Request.ContentType ?? "application/octet-stream", HttpContext.RequestAborted);
        return Ok(ApiResponse<bool>.Ok(true));
    }

    /// <summary>
    /// GET /api/media/internal-download/{key} — internal download endpoint cho Local storage provider.
    /// </summary>
    [HttpGet("internal-download/{**key}")]
    public async Task<ActionResult> InternalDownload(string key)
    {
        var stream = await _storageProvider.GetAsync(key, HttpContext.RequestAborted);
        return File(stream, "application/octet-stream");
    }
}