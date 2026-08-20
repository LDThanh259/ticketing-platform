namespace Ticketing.Media.Infrastructure.RabbitMq.Messages;

/// <summary>
/// Message yêu cầu transcode 1 video sang bản chuẩn 720p + thumbnail frame đầu.
/// Được publish vào queue <c>media.video.transcode</c>.
/// </summary>
public sealed record VideoTranscodeRequest(
    Guid MediaId,
    string StorageKey,
    string ContentType,
    long SizeBytes);
