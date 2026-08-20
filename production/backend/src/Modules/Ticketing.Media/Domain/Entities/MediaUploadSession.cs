namespace Ticketing.Media.Domain.Entities;

/// <summary>
/// Session upload chỉ dùng cho luồng chunked.
/// Lưu UploadId (S3 uploadId / Guid nội bộ), tổng số part, thời hạn.
/// </summary>
public class MediaUploadSession
{
    public Guid Id { get; private set; }
    public Guid MediaAssetId { get; private set; }
    public string UploadId { get; private set; } = null!;
    public long ChunkSizeBytes { get; private set; }
    public int TotalParts { get; private set; }
    public UploadSessionStatus Status { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public List<MediaUploadPart> Parts { get; private set; } = new();

    private MediaUploadSession() { }

    public static MediaUploadSession New(
        Guid mediaAssetId,
        string uploadId,
        long chunkSizeBytes,
        int totalParts,
        DateTime expiresAt)
    {
        return new MediaUploadSession
        {
            Id = Guid.NewGuid(),
            MediaAssetId = mediaAssetId,
            UploadId = uploadId,
            ChunkSizeBytes = chunkSizeBytes,
            TotalParts = totalParts,
            Status = UploadSessionStatus.InProgress,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        };
    }

    public void MarkCompleted() => Status = UploadSessionStatus.Completed;

    public void MarkAborted() => Status = UploadSessionStatus.Aborted;

    public void MarkExpired() => Status = UploadSessionStatus.Expired;
}

public enum UploadSessionStatus
{
    InProgress = 0,
    Completed = 1,
    Aborted = 2,
    Expired = 3
}

public class MediaUploadPart
{
    public Guid Id { get; private set; }
    public Guid UploadSessionId { get; private set; }
    public int PartNumber { get; private set; }
    public string? ETag { get; private set; }
    public long SizeBytes { get; private set; }
    public DateTime UploadedAt { get; private set; }

    private MediaUploadPart() { }

    public static MediaUploadPart New(
        Guid uploadSessionId,
        int partNumber,
        string? eTag,
        long sizeBytes)
    {
        return new MediaUploadPart
        {
            Id = Guid.NewGuid(),
            UploadSessionId = uploadSessionId,
            PartNumber = partNumber,
            ETag = eTag,
            SizeBytes = sizeBytes,
            UploadedAt = DateTime.UtcNow
        };
    }
}
