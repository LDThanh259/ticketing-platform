namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Provider nơi lưu trữ, quyết định nơi lưu (Local | MinIO).
/// <para>
/// Provider CHỈ quyết định nơi lưu, KHÔNG quyết định luồng upload.
/// Luồng do <see cref="IUploadStrategyResolver"/> quyết định dựa trên kích thước.
/// </para>
/// </summary>
public interface IStorageProvider
{
    Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct);
    Task<Stream> GetAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
    Task<string?> GetPresignedUploadUrlAsync(string key, TimeSpan expiry, CancellationToken ct);
    Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct);
    bool SupportsPresignedUrl { get; }
}
