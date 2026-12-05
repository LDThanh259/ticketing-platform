namespace Ticketing.Media.Options;

/// <summary>
/// Cấu hình module Media. Section: "Media".
/// </summary>
public class MediaModuleOptions
{
    public const string SectionName = "Media";

    /// <summary>"Local" | "MinIO"</summary>
    public string StorageProvider { get; set; } = "Local";

    /// <summary>Giới hạn kích thước tối đa (GB) một file.</summary>
    public int MaxFileSizeGb { get; set; } = 5;

    public string[] AllowedImageContentTypes { get; set; } =
        ["image/jpeg", "image/png", "image/webp"];

    /// <summary>
    /// Trần pixel (width × height) khi decode ảnh để sinh thumbnail. Chặn ảnh quá lớn
    /// và decompression bomb trước khi cấp phát bộ nhớ. 0 = dùng mặc định của service.
    /// </summary>
    public long MaxImagePixels { get; set; } = 25_000_000;

    /// <summary>
    /// Trần dung lượng file ảnh trước khi decode (byte). 0 = dùng mặc định của service.
    /// </summary>
    public long MaxImageBytes { get; set; } = 32 * 1024 * 1024;

    public string[] AllowedDocumentContentTypes { get; set; } =
        ["application/pdf"];

    public string[] AllowedVideoContentTypes { get; set; } =
        ["video/mp4", "video/quicktime", "video/webm"];

    /// <summary>≤ DirectUploadMaxMb → direct multipart upload.</summary>
    public long DirectUploadMaxMb { get; set; } = 10;

    /// <summary>≤ PresignedSingleMaxMb → presigned single URL.</summary>
    public long PresignedSingleMaxMb { get; set; } = 100;

    /// <summary>&gt; ChunkedUploadMinMb → chunked/multipart upload.</summary>
    public long ChunkedUploadMinMb { get; set; } = 100;

    /// <summary>Kích thước mỗi part (MB) cho chunked upload.</summary>
    public long ChunkSizeMb { get; set; } = 8;

    /// <summary>Thời gian session tồn tại (giờ) trước khi bị expire.</summary>
    public int SessionExpiryHours { get; set; } = 24;

    public LocalStorageOptions Local { get; set; } = new();
    public MinioOptions MinIO { get; set; } = new();
    public MediaTranscodeOptions Transcode { get; set; } = new();

    public long DirectUploadMaxBytes => DirectUploadMaxMb * 1024 * 1024;
    public long PresignedSingleMaxBytes => PresignedSingleMaxMb * 1024 * 1024;
    public long ChunkedUploadMinBytes => ChunkedUploadMinMb * 1024 * 1024;
    public long ChunkSizeBytes => ChunkSizeMb * 1024 * 1024;
    public long MaxFileSizeBytes => (long)MaxFileSizeGb * 1024 * 1024 * 1024;
}

public class LocalStorageOptions
{
    public string RootPath { get; set; } = "/data/media";
}

public class MinioOptions
{
    /// <summary>Endpoint used by the API to access MinIO inside its network.</summary>
    public string Endpoint { get; set; } = "minio:9000";
    /// <summary>Endpoint included in presigned URLs returned to browsers; defaults to Endpoint.</summary>
    public string? PublicEndpoint { get; set; }
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string BucketName { get; set; } = "ticketing-media";
    public bool UseSsl { get; set; }
    public int PresignedUrlExpiryMinutes { get; set; } = 15;
}

public class MediaTranscodeOptions
{
    public string FfmpegPath { get; set; } = "ffmpeg";
    /// <summary>0 keeps ffmpeg defaults; a positive value caps codec/filter threads per process.</summary>
    public int Threads { get; set; }
    public int TimeoutSeconds { get; set; } = 300;
    public int MaxAttempts { get; set; } = 5;
}
