namespace Ticketing.Media.Domain.Enums;

/// <summary>
/// Trạng thái vòng đời của một MediaAsset.
/// </summary>
public enum MediaStatus
{
    Pending = 0,
    Uploading = 1,
    Processing = 2,
    Ready = 3,
    Failed = 4,
    Deleted = 5
}

/// <summary>
/// Phân loại nội dung media.
/// </summary>
public enum MediaKind
{
    Image = 0,
    Document = 1,
    Video = 2
}

/// <summary>
/// Chiến lược upload được resolver chọn dựa trên kích thước khai báo.
/// Client KHÔNG được chọn; server tự quyết định.
/// </summary>
public enum UploadStrategy
{
    Direct = 0,
    PresignedSingle = 1,
    Chunked = 2
}

/// <summary>
/// Kiểu biến thể được sinh ra sau xử lý (thumbnail, transcode...).
/// </summary>
public enum MediaVariantType
{
    Thumbnail_200 = 0,
    HLS_720p = 1
}
