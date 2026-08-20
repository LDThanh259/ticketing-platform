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
        var command = new InitChunkedUploadCommand
        {
            OwnerModule = request.OwnerModule,
            OwnerEntityId = request.OwnerEntityId,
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
    /// PUT /api/media/large-upload/{sessionId}/parts/{partNumber} — upload 1 part (chỉ Local).
    /// </summary>
    [HttpPut("{sessionId:guid}/parts/{partNumber:int}")]
    [RequestSizeLimit(100 * 1024 * 1024)] // 100MB per part
    public async Task<ActionResult<ApiResponse<UploadedPartDto>>> UploadPart(
        Guid sessionId,
        int partNumber)
    {
        var chunked = _storageProvider as IChunkedStorageProvider
            ?? throw new InvalidOperationException("Configured storage provider does not support chunked upload.");

        var session = await _sessionRepository.GetSessionByIdAsync(sessionId, HttpContext.RequestAborted);
        if (session is null)
        {
            return NotFound(ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound));
        }

        var asset = await _mediaRepository.GetByIdAsync(session.MediaAssetId, HttpContext.RequestAborted);
        if (asset is null)
        {
            return NotFound(ApiProblem.Result(HttpContext, 404, BusinessErrorCodes.NotFound));
        }

        await using var stream = Request.Body;
        var etag = await chunked.UploadPartAsync(asset.StorageKey, session.UploadId, partNumber, stream, HttpContext.RequestAborted);

        // Lưu thông tin part vào DB
        var part = MediaUploadPart.New(sessionId, partNumber, etag, Request.ContentLength ?? 0);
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
        var parts = await _sessionRepository.GetPartsAsync(sessionId, HttpContext.RequestAborted);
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
        return Ok(ApiResponse<CompleteUploadResponse>.Ok(new CompleteUploadResponse
        {
            SessionId = session.Id,
            MediaId = session.MediaAssetId,
            Status = MediaStatus.Ready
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
}