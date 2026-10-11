using Ticketing.Media.Api.DTOs;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Media.Api.Controllers;

[ApiController]
[Route("api/media/large-upload")]
public class LargeMediaUploadController : ControllerBase
{
    private readonly IMediaService _mediaService;
    private readonly IUploadSessionRepository _sessionRepository;
    private readonly IMediaRepository _mediaRepository;
    private readonly IStorageProvider _storageProvider;
    private readonly ILogger<LargeMediaUploadController> _logger;

    public LargeMediaUploadController(
        IMediaService mediaService,
        IUploadSessionRepository sessionRepository,
        IMediaRepository mediaRepository,
        IStorageProvider storageProvider,
        ILogger<LargeMediaUploadController> logger)
    {
        _mediaService = mediaService;
        _sessionRepository = sessionRepository;
        _mediaRepository = mediaRepository;
        _storageProvider = storageProvider;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/media/large-upload/init — khởi tạo chunked session.
    /// </summary>
    [HttpPost("init")]
    public async Task<ActionResult<ApiResponse<InitChunkedUploadResponse>>> InitChunked(
        [FromBody] InitChunkedUploadRequest request)
    {
        var organizationId = ReadOrganizationId(HttpContext);
        if (organizationId is null) return Forbid();
        var command = new InitChunkedUploadCommand
        {
            OwnerModule = request.OwnerModule,
            OwnerEntityId = request.OwnerEntityId,
            OrganizationId = organizationId,
            FileName = request.FileName,
            ContentType = request.ContentType,
            SizeBytes = request.SizeBytes
        };

        var session = await _mediaService.InitiateChunkedUploadAsync(command, HttpContext.RequestAborted);
        return Ok(ApiResponse<InitChunkedUploadResponse>.Ok(new InitChunkedUploadResponse
        {
            SessionId = session.Id,
            MediaId = session.MediaAssetId,
            ChunkSizeBytes = session.ChunkSizeBytes,
            TotalParts = session.TotalParts,
            ExpiresAt = session.ExpiresAt
        }));
    }

    /// <summary>
    /// PUT /api/media/large-upload/{sessionId}/parts/{partNumber} — upload 1 part.
    /// </summary>
    [HttpPut("{sessionId:guid}/parts/{partNumber:int}")]
    [RequestSizeLimit(100 * 1024 * 1024)] // 100MB per part
    public async Task<ActionResult<ApiResponse<UploadedPartDto>>> UploadPart(
        Guid sessionId,
        int partNumber)
    {
        var chunked = _storageProvider as IChunkedStorageProvider
            ?? throw new InvalidOperationException("Configured storage provider does not support chunked upload.");

        MediaUploadSession session;
        try { session = await _mediaService.GetUploadSessionAsync(sessionId, HttpContext.RequestAborted); }
        catch (NotFoundException) { return ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound); }
        if (session.Status != UploadSessionStatus.InProgress || session.ExpiresAt <= DateTime.UtcNow)
            return ApiProblem.Result(HttpContext, 409, BusinessErrorCodes.Conflict);
        if (partNumber < 1 || partNumber > session.TotalParts)
            return ApiProblem.Result(HttpContext, 400, BusinessErrorCodes.ValidationError);
        var asset = await _mediaRepository.GetByIdAsync(session.MediaAssetId, HttpContext.RequestAborted)
            ?? throw new InvalidOperationException("Upload asset disappeared.");
        if (!Request.ContentLength.HasValue || Request.ContentLength.Value <= 0 ||
            Request.ContentLength.Value > session.ChunkSizeBytes ||
            (partNumber < session.TotalParts && Request.ContentLength.Value != session.ChunkSizeBytes))
            return ApiProblem.Result(HttpContext, 400, BusinessErrorCodes.ValidationError);

        await using var stream = Request.Body;
        var sizeBytes = Request.ContentLength.Value;
        var etag = await chunked.UploadPartAsync(asset.StorageKey, session.UploadId, partNumber, stream, sizeBytes, HttpContext.RequestAborted);

        // Lưu thông tin part vào DB
        var part = MediaUploadPart.New(sessionId, partNumber, etag, sizeBytes);
        await _sessionRepository.AddPartAsync(part, HttpContext.RequestAborted);

        return Ok(ApiResponse<UploadedPartDto>.Ok(new UploadedPartDto
        {
            PartNumber = partNumber,
            SizeBytes = part.SizeBytes
        }));
    }

    /// <summary>
    /// GET /api/media/large-upload/{sessionId}/parts — danh sách part đã upload (resume).
    /// </summary>
    [HttpGet("{sessionId:guid}/parts")]
    public async Task<ActionResult<ApiResponse<List<UploadedPartDto>>>> ListParts(Guid sessionId)
    {
        MediaUploadSession session;
        try { session = await _mediaService.GetUploadSessionAsync(sessionId, HttpContext.RequestAborted); }
        catch (NotFoundException) { return ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound); }
        if (session.Status != UploadSessionStatus.InProgress)
            return ApiProblem.Result(HttpContext, 409, BusinessErrorCodes.Conflict);
        var parts = await _sessionRepository.GetPartsAsync(session.Id, HttpContext.RequestAborted);
        var dtos = parts.Select(p => new UploadedPartDto
        {
            PartNumber = p.PartNumber,
            SizeBytes = p.SizeBytes
        }).ToList();
        return Ok(ApiResponse<List<UploadedPartDto>>.Ok(dtos));
    }

    /// <summary>
    /// POST /api/media/large-upload/{sessionId}/complete — hoàn tất chunked upload.
    /// </summary>
    [HttpPost("{sessionId:guid}/complete")]
    public async Task<ActionResult<ApiResponse<CompleteUploadResponse>>> Complete(Guid sessionId)
    {
        var session = await _mediaService.CompleteChunkedUploadAsync(sessionId, HttpContext.RequestAborted);
        var asset = await _mediaService.GetAssetAsync(session.MediaAssetId, HttpContext.RequestAborted)
            ?? throw new InvalidOperationException("Upload asset disappeared.");
        return Ok(ApiResponse<CompleteUploadResponse>.Ok(new CompleteUploadResponse
        {
            SessionId = session.Id,
            MediaId = session.MediaAssetId,
            Status = asset.Status
        }));
    }

    /// <summary>
    /// DELETE /api/media/large-upload/{sessionId} — huỷ chunked upload.
    /// </summary>
    [HttpDelete("{sessionId:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> Abort(Guid sessionId)
    {
        await _mediaService.AbortChunkedUploadAsync(sessionId, HttpContext.RequestAborted);
        return Ok(ApiResponse<bool>.Ok(true));
    }

    private static Guid? ReadOrganizationId(HttpContext context)
    {
        var value = context.Request.Headers["X-Organization-Id"].FirstOrDefault();
        return Guid.TryParse(value, out var organizationId) && organizationId != Guid.Empty
            ? organizationId
            : null;
    }
}
