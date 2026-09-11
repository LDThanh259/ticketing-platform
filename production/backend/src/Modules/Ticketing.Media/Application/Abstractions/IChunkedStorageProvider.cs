namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Provider nơi lưu trữ hỗ trợ chunked upload dùng native multipart API.
/// Client upload từng part lên API (hoặc presigned URL), sau đó API gọi
/// CompleteMultipartUploadAsync để nối các part thành object cuối.
/// </summary>
public interface IChunkedStorageProvider
{
    Task<string> InitiateMultipartUploadAsync(string key, string contentType, CancellationToken ct);
    Task<PartUploadInfo> GetPartUploadUrlAsync(string key, string uploadId, int partNumber, Guid sessionId, CancellationToken ct);
    Task<string> UploadPartAsync(string key, string uploadId, int partNumber, Stream content, long sizeBytes, CancellationToken ct);
    Task<string> CompleteMultipartUploadAsync(string key, string uploadId, List<PartETag> parts, CancellationToken ct);
    Task AbortMultipartUploadAsync(string key, string uploadId, CancellationToken ct);
    Task<List<PartInfo>> ListUploadedPartsAsync(string key, string uploadId, CancellationToken ct);
}

/// <summary>Thông tin part upload. Có thể có presigned URL hoặc không.</summary>
public sealed record PartUploadInfo
{
    public required string UploadId { get; init; }
    public int PartNumber { get; init; }
    public string? UploadUrl { get; init; }
}

/// <summary>Thông tin một part đã upload (dùng cho resume).</summary>
public sealed record PartInfo
{
    public int PartNumber { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset? LastModified { get; init; }
    public string? DownloadUrl { get; init; }
    public string? ETag { get; init; }
}

/// <summary>ETag của một part đã upload xong để complete.</summary>
public sealed record PartETag
{
    public required int PartNumber { get; init; }
    public required string ETag { get; init; }
}
