using System.Diagnostics;
using Microsoft.Extensions.Options;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Domain.Events;
using Ticketing.Media.Infrastructure.RabbitMq.Messages;
using Ticketing.Media.Options;

namespace Ticketing.Media.Infrastructure.Workers;

/// <summary>
/// Xử lý transcode 1 video bằng ffmpeg: tạo mp4 720p và thumbnail frame đầu.
/// </summary>
public sealed class MediaTranscodeService
{
    private const string TranscodedContentType = "video/mp4";

    private readonly IStorageProvider _storageProvider;
    private readonly IMediaRepository _mediaRepository;
    private readonly IOutboxRepository _outboxRepository;
    private readonly MediaModuleOptions _options;
    private readonly ILogger<MediaTranscodeService> _logger;

    public MediaTranscodeService(
        IStorageProvider storageProvider,
        IMediaRepository mediaRepository,
        IOutboxRepository outboxRepository,
        IOptions<MediaModuleOptions> options,
        ILogger<MediaTranscodeService> logger)
    {
        _storageProvider = storageProvider;
        _mediaRepository = mediaRepository;
        _outboxRepository = outboxRepository;
        _options = options.Value;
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

        if (asset.Status != MediaStatus.Processing)
        {
            _logger.LogInformation(
                "Skipping video transcode for media {MediaId} in status {Status}.",
                request.MediaId,
                asset.Status);
            return;
        }

        var tempDir = Directory.CreateTempSubdirectory("media-transcode-");
        try
        {
            var inputPath = Path.Combine(tempDir.FullName, "input");
            var videoPath = Path.Combine(tempDir.FullName, "720p.mp4");
            var thumbnailPath = Path.Combine(tempDir.FullName, "thumb-200.png");

            await using (var source = await _storageProvider.GetAsync(asset.StorageKey, ct))
            await using (var file = File.Create(inputPath))
            {
                await source.CopyToAsync(file, ct);
            }

            var threadOptions = _options.Transcode.Threads > 0
                ? $"-threads {Math.Clamp(_options.Transcode.Threads, 1, 64)} -filter_threads {Math.Clamp(_options.Transcode.Threads, 1, 64)} "
                : string.Empty;
            await RunFfmpegAsync(
                $"-y {threadOptions}-i {Quote(inputPath)} -vf scale=-2:720 -c:v libx264 -preset veryfast -crf 23 -c:a aac -movflags +faststart {threadOptions}{Quote(videoPath)}",
                ct);
            await RunFfmpegAsync(
                $"-y {threadOptions}-i {Quote(inputPath)} -ss 00:00:01 -vframes 1 -vf scale=200:-1 {threadOptions}{Quote(thumbnailPath)}",
                ct);

            var videoKey = $"{asset.StorageKey}.720p.mp4";
            await using (var video = File.OpenRead(videoPath))
            {
                await _storageProvider.SaveAsync(videoKey, video, TranscodedContentType, ct);
                asset.Variants.Add(MediaVariant.New(asset.Id, MediaVariantType.HLS_720p, videoKey, null, 720, video.Length));
            }

            var thumbnailKey = $"{asset.StorageKey}.thumb-200.png";
            await using (var thumbnail = File.OpenRead(thumbnailPath))
            {
                await _storageProvider.SaveAsync(thumbnailKey, thumbnail, "image/png", ct);
                asset.Variants.Add(MediaVariant.New(asset.Id, MediaVariantType.Thumbnail_200, thumbnailKey, 200, null, thumbnail.Length));
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }

        asset.MarkReady();

        await _mediaRepository.CommitWithOutboxAsync(
            (connection, transaction) => connection is null
                ? _outboxRepository.WriteAsync(
                    "media",
                    asset.Id.ToString(),
                    "media.ready",
                    new MediaReadyEvent(asset.Id, asset.StorageKey, asset.ContentType, asset.Kind, DateTimeOffset.UtcNow),
                    ct)
                : _outboxRepository.WriteAsync(
                    "media",
                    asset.Id.ToString(),
                    "media.ready",
                    new MediaReadyEvent(asset.Id, asset.StorageKey, asset.ContentType, asset.Kind, DateTimeOffset.UtcNow),
                    connection,
                    transaction,
                    ct),
            ct);

        _logger.LogInformation(
            "Video {MediaId} transcoded to 720p and marked ready.",
            request.MediaId);
    }

    public async Task MarkFailedAsync(Guid mediaId, string reason, CancellationToken ct = default)
    {
        var asset = await _mediaRepository.GetByIdAsync(mediaId, ct);
        if (asset is null)
        {
            _logger.LogWarning("Cannot mark missing media {MediaId} failed after transcode retries.", mediaId);
            return;
        }

        // A delayed terminal retry must never overwrite a newer Ready or Deleted state.
        if (asset.Status != MediaStatus.Processing)
            return;

        asset.MarkFailed(reason);
        await _mediaRepository.UpdateAsync(asset, ct);
    }

    public static async Task VerifyFfmpegAvailableAsync(string executable, CancellationToken ct = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-version");

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Required ffmpeg executable '{executable}' could not start.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new InvalidOperationException($"Required ffmpeg executable '{executable}' is unavailable.", ex);
        }

        using (process)
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token))
        {
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException ex)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                if (ct.IsCancellationRequested)
                    throw;
                throw new InvalidOperationException($"Required ffmpeg executable '{executable}' timed out.", ex);
            }

            var output = await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0 || !output.StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Required ffmpeg executable '{executable}' failed its -version check: {error}");
        }
    }

    private async Task RunFfmpegAsync(string arguments, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_options.Transcode.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = _options.Transcode.FfmpegPath,
            Arguments = arguments,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Could not start ffmpeg.");

        var errorTask = process.StandardError.ReadToEndAsync(linked.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"ffmpeg exceeded {_options.Transcode.TimeoutSeconds} seconds.");
        }

        var error = await errorTask;

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg failed with exit code {process.ExitCode}: {error}");
        }
    }

    private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";
}
