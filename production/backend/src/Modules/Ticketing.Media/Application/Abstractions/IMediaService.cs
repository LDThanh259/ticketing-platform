using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Domain.Entities;

namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Orchestrates uploads across strategies and post-processing (resize/transcode).
/// Internal to the Media module.
/// </summary>
public interface IMediaService
{
    /// <summary>
    /// Người dùng hiện tại còn được ghi tiếp vào upload này không: cùng quy tắc lúc tạo intent
    /// (quyền tải lên của tổ chức, hoặc <c>event.media.upload</c> trên sự kiện của ảnh).
    /// </summary>
    Task<bool> CanWriteUploadAsync(MediaAsset asset, CancellationToken ct = default);

    Task<MediaAsset> CreateDirectUploadAsync(
        DirectUploadCommand command,
        CancellationToken cancellationToken = default);

    Task<UploadIntentResult> CreateUploadIntentAsync(
        UploadIntentCommand command,
        CancellationToken cancellationToken = default);

    Task<MediaAsset> ConfirmPresignedUploadAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default);

    Task<MediaAsset?> GetAssetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Stream?> OpenAssetStreamAsync(Guid id, CancellationToken cancellationToken = default);

    Task<(Stream Stream, string ContentType)?> OpenPublicThumbnailStreamAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    /// <summary>Ảnh catalog public thu nhỏ theo chiều rộng cho phép (WebP), hoặc null.</summary>
    Task<(Stream Stream, string ContentType)?> OpenPublicResizedImageAsync(
        Guid id,
        int width,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Presigned URL để browser tải thẳng ảnh media công khai từ object storage, hoặc
    /// <c>null</c> khi phải stream qua API. Chỉ trả URL cho asset đã qua đúng chính sách
    /// public (Ready + Image + cho phép public); xem <c>MediaService</c>.
    /// </summary>
    Task<string?> GetPublicDownloadRedirectUrlAsync(Guid id, CancellationToken cancellationToken = default);

    Task<MediaUploadSession> InitiateChunkedUploadAsync(
        InitChunkedUploadCommand command,
        CancellationToken cancellationToken = default);

    Task<PartUploadInfo> GetPartUploadUrlAsync(
        Guid sessionId,
        int partNumber,
        CancellationToken cancellationToken = default);

    Task<MediaUploadSession> GetUploadSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);

    Task<MediaUploadSession> CompleteChunkedUploadAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task AbortChunkedUploadAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
