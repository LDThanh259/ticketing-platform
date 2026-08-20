using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Domain.Events;
using Ticketing.Media.Infrastructure.RabbitMq.Messages;

namespace Ticketing.Media.Infrastructure.Workers;

/// <summary>
/// Xử lý transcode 1 video: đọc từ storage, (tuỳ chọn) gọi ffmpeg nếu có,
/// và đánh dấu asset Ready. Khi chưa có ffmpeg trong môi trường chạy,
/// worker vẫn hoàn tất luồng bằng cách đánh dấu Ready + ghi MediaReadyEvent
/// (dev fallback, tránh chặn upload video).
/// </summary>
public sealed class MediaTranscodeService
{
    private readonly IMediaRepository _mediaRepository;
    private readonly IOutboxRepository _outboxRepository;
    private readonly ILogger<MediaTranscodeService> _logger;

    public MediaTranscodeService(
        IMediaRepository mediaRepository,
        IOutboxRepository outboxRepository,
        ILogger<MediaTranscodeService> logger)
    {
        _mediaRepository = mediaRepository;
        _outboxRepository = outboxRepository;
        _logger = logger;
    }

    public async Task TranscodeAsync(VideoTranscodeRequest request, CancellationToken ct = default)
    {
        var asset = await _mediaRepository.GetByIdAsync(request.MediaId, ct);
        if (asset is null)
        {
            _logger.LogWarning("Media asset {MediaId} not found for transcode; skipping.", request.MediaId);
            return;
        }

        if (asset.Status == MediaStatus.Ready)
        {
            return;
        }

        // MVP: không có ffmpeg → đánh dấu Ready và publish MediaReadyEvent.
        // Khi tích hợp ffmpeg thật, gọi binary tại đây (transcode 720p + thumbnail).
        asset.MarkReady();
        await _mediaRepository.UpdateAsync(asset, ct);

        await _outboxRepository.WriteAsync(
            "media",
            asset.Id.ToString(),
            "media.ready",
            new MediaReadyEvent(asset.Id, asset.StorageKey, asset.ContentType, asset.Kind, DateTimeOffset.UtcNow),
            ct);

        _logger.LogInformation(
            "Video {MediaId} marked ready (no ffmpeg configured; transcode skipped).",
            request.MediaId);
    }
}
