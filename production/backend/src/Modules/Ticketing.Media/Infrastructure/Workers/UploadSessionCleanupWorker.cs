using Microsoft.Extensions.Hosting;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Media.Infrastructure.Workers;

/// <summary>
/// Dọn dẹp các upload session hết hạn (InProgress, ExpiresAt < now).
/// Gọi AbortMultipartUploadAsync trên storage để dọn rác part.
/// </summary>
public sealed class UploadSessionCleanupWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<UploadSessionCleanupWorker> _logger;

    public UploadSessionCleanupWorker(
        IServiceProvider serviceProvider,
        ILogger<UploadSessionCleanupWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("UploadSessionCleanupWorker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
                await CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Upload session cleanup failed.");
            }
        }
    }

    private async Task CleanupAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<IUploadSessionRepository>();
        var assets = scope.ServiceProvider.GetRequiredService<IMediaRepository>();
        var storage = scope.ServiceProvider.GetRequiredService<IStorageProvider>();
        var chunked = storage as IChunkedStorageProvider;

        var expired = await sessions.GetExpiredSessionsAsync(DateTime.UtcNow, cancellationToken);
        foreach (var session in expired)
        {
            try
            {
                if (!await sessions.TryClaimExpiredSessionAsync(session.Id, DateTime.UtcNow, cancellationToken))
                    continue;
                if (chunked is not null)
                {
                    var asset = await assets.GetByIdAsync(session.MediaAssetId, cancellationToken);
                    if (asset is not null)
                    {
                        await chunked.AbortMultipartUploadAsync(asset.StorageKey, session.UploadId, cancellationToken);
                    }
                }

                _logger.LogInformation("Expired upload session {SessionId} cleaned up.", session.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to clean up session {SessionId}.", session.Id);
            }
        }
    }
}
