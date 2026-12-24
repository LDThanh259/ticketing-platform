using Ticketing.Media.Api.DTOs;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Enums;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Media.Infrastructure.Storage.Local;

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
    private readonly IMediaRepository _repository;
    private readonly LocalStorageUrlSigner _signer;
    private readonly IOrgPermissionEvaluator _permissions;

    public MediaController(
        IMediaService mediaService,
        IStorageProvider storageProvider,
        ICurrentUserContext currentUser,
        ILogger<MediaController> logger,
        IMediaRepository repository,
        LocalStorageUrlSigner signer,
        IOrgPermissionEvaluator permissions)
    {
        _mediaService = mediaService;
        _storageProvider = storageProvider;
        _currentUser = currentUser;
        _logger = logger;
        _repository = repository;
        _signer = signer;
        _permissions = permissions;
    }

    /// <summary>
    /// POST /api/media — direct upload (multipart/form-data, ≤10MB).
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(10 * 1024 * 1024)] // 10MB
    public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> UploadDirect(
        [FromForm] DirectUploadRequest request)
    {
        if (HttpContext.Features.Get<Ticketing.Infrastructure.Auth.TicketboxImportOwner>() is not null &&
            (request.OwnerModule != "Catalog" || request.OwnerEntityId is not null)) return Forbid();
        if (request.File is null || request.File.Length == 0)
        {
            return BadRequest(ApiResponse<MediaAssetResponse>.Fail(
                BusinessErrorCodes.ValidationError, "File is required."));
        }
        var organizationId = ReadOrganizationId(HttpContext);
        if (organizationId is null) return Forbid();

        await using var stream = request.File.OpenReadStream();
        var command = new DirectUploadCommand
        {
            OwnerModule = request.OwnerModule,
            OwnerEntityId = request.OwnerEntityId,
            OrganizationId = organizationId,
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
        var organizationId = ReadOrganizationId(HttpContext);
        if (organizationId is null) return Forbid();
        var command = new Application.Dtos.UploadIntentCommand
        {
            OwnerModule = request.OwnerModule,
            OwnerEntityId = request.OwnerEntityId,
            OrganizationId = organizationId,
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
    /// GET /api/media/{id}/download — ảnh catalog công khai redirect sang presigned URL
    /// (MinIO) để API không phải proxy bytes; mọi trường hợp khác stream như cũ.
    /// </summary>
    [HttpGet("{id:guid}/download")]
    public async Task<ActionResult> Download(Guid id)
    {
        // Chỉ ảnh đã qua chính sách public mới có URL trả về (service tự chặn phần còn lại).
        var redirectUrl = await _mediaService.GetPublicDownloadRedirectUrlAsync(id, HttpContext.RequestAborted);
        if (redirectUrl is not null)
        {
            // Cố tình KHÔNG dùng Redirect(...): RedirectResult mặc định chỉ nhận URL local
            // (AllowAbsoluteUrl = false) nên sẽ ném exception với URL MinIO. Tự đặt header
            // Location giữ URL có chữ ký nằm ngoài mọi log của tầng MVC. URL presigned sống
            // ngắn nên response không được cache lâu hơn nó, và không được báo lại qua Referer.
            Response.Headers.CacheControl = "no-store";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            Response.Headers.Location = redirectUrl;
            return new StatusCodeResult(StatusCodes.Status302Found);
        }

        var stream = await _mediaService.OpenAssetStreamAsync(id, HttpContext.RequestAborted);
        if (stream is null)
        {
            return ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound);
        }

        // OpenAssetStreamAsync already applies the public/owner authorization policy.
        // Read metadata directly so anonymous public reads do not re-enter owner-only GetAssetAsync.
        var asset = await _repository.GetByIdAsync(id, HttpContext.RequestAborted);
        return File(stream, asset?.ContentType ?? "application/octet-stream", asset?.FileName);
    }

    /// <summary>GET /api/media/{id}/thumbnail — stable public thumbnail URL for email and embeds.</summary>
    [HttpGet("{id:guid}/thumbnail")]
    public async Task<ActionResult> DownloadThumbnail(Guid id)
    {
        var image = await _mediaService.OpenPublicThumbnailStreamAsync(id, HttpContext.RequestAborted);
        if (image is null)
            return NotFound(ApiResponse<MediaAssetResponse>.Fail(
                BusinessErrorCodes.NotFound, "Public media thumbnail not found."));

        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Value.Stream, image.Value.ContentType);
    }

    /// <summary>
    /// GET /api/media/{id}/image?w=480|960|1600 — ảnh catalog public đã thu nhỏ (WebP) cho thẻ
    /// sự kiện và banner. Media id gắn với đúng một nội dung (đổi ảnh là id mới) nên cho phép
    /// trình duyệt cache dài; thời hạn vẫn giới hạn 1 ngày như thumbnail để sự kiện bị gỡ khỏi
    /// public không còn ảnh nằm mãi trong cache.
    /// </summary>
    [HttpGet("{id:guid}/image")]
    public async Task<ActionResult> DownloadResizedImage(Guid id, [FromQuery(Name = "w")] int width = 960)
    {
        var image = await _mediaService.OpenPublicResizedImageAsync(id, width, HttpContext.RequestAborted);
        if (image is null)
            return ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound);

        Response.Headers.CacheControl = "public, max-age=86400, stale-while-revalidate=604800";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Value.Stream, image.Value.ContentType);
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
    /// Requires the signed token query parameter and an authenticated asset owner; Pending assets only.
    /// </summary>
    [HttpPut("internal-upload/{**key}")]
    [RequestSizeLimit(100 * 1024 * 1024)] // 100MB
    public Task<ActionResult> InternalUpload(string key, [FromQuery] string? token = null)
        => InternalTransfer(key, token, "upload");

    /// <summary>
    /// GET /api/media/internal-download/{key} — internal download endpoint cho Local storage provider.
    /// Requires the signed token query parameter and an authenticated asset owner; Ready assets only.
    /// </summary>
    [HttpGet("internal-download/{**key}")]
    public Task<ActionResult> InternalDownload(string key, [FromQuery] string? token = null)
        => InternalTransfer(key, token, "download");

    private async Task<ActionResult> InternalTransfer(string key, string? token, string purpose)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        try
        {
            if (!_currentUser.IsAuthenticated || _currentUser.UserId is null || string.IsNullOrEmpty(token))
                return TransferError(401);
            if (_storageProvider is not LocalStorageProvider local) return TransferError(404);
            local.ResolvePath(key);
            if (!_signer.Validate(token, key, purpose, Request.Method)) return TransferError(403);

            var asset = await _repository.GetByStorageKeyAsync(key, HttpContext.RequestAborted);
            if (asset is null || asset.Status == MediaStatus.Deleted ||
                !string.Equals(asset.StorageProvider, "Local", StringComparison.OrdinalIgnoreCase))
                return TransferError(404);
            if (asset.CreatedBy != _currentUser.UserId) return TransferError(403);
            if (asset.CreatedOrganizationId is { } organizationId &&
                ReadOrganizationId(HttpContext) != organizationId) return TransferError(403);
            if (purpose == "upload")
            {
                // Endpoint này ghi thẳng vào storage, KHÔNG đi qua MediaService, nên phải tự
                // hỏi quyền: nếu chỉ dựa vào check lúc tạo intent thì thu hồi membership
                // giữa lúc lấy URL và lúc PUT là không có tác dụng. Cùng mức kiểm với
                // EnsureUploadPermissionAsync trong service.
                if (asset.CreatedOrganizationId is not { } uploadOrg ||
                    _currentUser.UserId is not Guid uploadActor ||
                    !await _permissions.HasPermissionAsync(
                        uploadActor, MediaPermissions.UploadOrg, uploadOrg, HttpContext.RequestAborted))
                    return TransferError(403);
                if (asset.Status != MediaStatus.Pending) return TransferError(403);
                await _storageProvider.SaveAsync(key, Request.Body, asset.ContentType, HttpContext.RequestAborted);
                return Ok(ApiResponse<bool>.Ok(true));
            }
            if (asset.Status != MediaStatus.Ready) return TransferError(404);
            return File(await _storageProvider.GetAsync(key, HttpContext.RequestAborted), "application/octet-stream");
        }
        catch (ValidationException) { return TransferError(400); }
        catch (ArgumentException) { return TransferError(400); }
        catch (FileNotFoundException) { return TransferError(404); }
        catch (DirectoryNotFoundException) { return TransferError(404); }
        catch (UnauthorizedAccessException) { return TransferError(403); }
        catch (IOException) { return TransferError(500); }
    }

    private static Guid? ReadOrganizationId(HttpContext context)
    {
        var value = context.Request.Headers["X-Organization-Id"].FirstOrDefault();
        return Guid.TryParse(value, out var organizationId) && organizationId != Guid.Empty
            ? organizationId
            : null;
    }

    private ActionResult TransferError(int status)
        => ApiProblem.Result(HttpContext, status, ApiProblem.CodeForStatus(status));
}
