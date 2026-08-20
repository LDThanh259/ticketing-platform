namespace Ticketing.Media.Infrastructure.RabbitMq;

/// <summary>
/// Tên queue RabbitMQ dùng chung trong module Media.
/// </summary>
public static class MediaQueues
{
    /// <summary>Queue yêu cầu transcode video (media.video.transcode).</summary>
    public const string VideoTranscode = "media.video.transcode";
}
