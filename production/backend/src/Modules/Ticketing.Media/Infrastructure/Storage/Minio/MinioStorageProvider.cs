using Minio;
using Minio.DataModel.Args;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Media.Options;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Infrastructure.Storage.Local;

namespace Ticketing.Media.Infrastructure.Storage.Minio;

/// <summary>
/// Minio (S3-compatible) storage.
/// Direct &amp; Presigned: dùng PutObjectAsync / PresignedPutObjectAsync (public API).
/// Chunked: Minio SDK 6.0.0 không expose multipart args public → phải nhận part từ API,
///         merge local rồi PutObjectAsync object cuối. Đây là giải pháp pragmatik cho phiên bản
///         SDK hiện tại (nâng cấp lên 6.0.3+ sẽ dùng native S3 Multipart).
/// </summary>
public sealed class MinioStorageProvider : IStorageProvider, IChunkedStorageProvider
{
    private readonly IMinioClient _client;
    private readonly MinioOptions _options;
    private readonly LocalStorageProvider _localFallback;

    public MinioStorageProvider(IMinioClient client, IOptions<MediaModuleOptions> options)
    {
        _client = client;
        _options = options.Value.MinIO;
        _localFallback = new LocalStorageProvider(options, NullLogger<LocalStorageProvider>.Instance);
    }

    public bool SupportsPresignedUrl => true;

    public async Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        var args = new PutObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key)
            .WithStreamData(content)
            .WithObjectSize(content.Length)
            .WithContentType(contentType);
        await _client.PutObjectAsync(args, ct);
        return key;
    }

    public async Task<Stream> GetAsync(string key, CancellationToken ct)
    {
        var ms = new MemoryStream();
        var args = new GetObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key)
            .WithCallbackStream(s => s.CopyTo(ms));
        _ = await _client.GetObjectAsync(args, ct);
        ms.Position = 0;
        return ms;
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        await _client.RemoveObjectAsync(new RemoveObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key), ct);
    }

    public async Task<string?> GetPresignedUploadUrlAsync(string key, TimeSpan expiry, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        return await _client.PresignedPutObjectAsync(new PresignedPutObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key)
            .WithExpiry((int)expiry.TotalSeconds));
    }

    public async Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        return await _client.PresignedGetObjectAsync(new PresignedGetObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key)
            .WithExpiry((int)expiry.TotalSeconds));
    }

    // ---- Chunked: dùng local temp + final PutObjectAsync ----

    public Task<string> InitiateMultipartUploadAsync(string key, string contentType, CancellationToken ct)
        => _localFallback.InitiateMultipartUploadAsync(key, contentType, ct);

    public Task<PartUploadInfo> GetPartUploadUrlAsync(string key, string uploadId, int partNumber, CancellationToken ct)
        => _localFallback.GetPartUploadUrlAsync(key, uploadId, partNumber, ct);

    public Task<string> UploadPartAsync(string key, string uploadId, int partNumber, Stream content, CancellationToken ct)
        => _localFallback.UploadPartAsync(key, uploadId, partNumber, content, ct);

    public async Task<string> CompleteMultipartUploadAsync(string key, string uploadId, List<PartETag> parts, CancellationToken ct)
    {
        // Merge parts local → upload final object lên MinIO.
        var mergedStream = await _localFallback.MergePartsAsync(key, uploadId, parts, ct);
        var result = await SaveAsync(key, mergedStream, "application/octet-stream", ct);
        await _localFallback.AbortMultipartUploadAsync(key, uploadId, ct);
        return result;
    }

    public Task AbortMultipartUploadAsync(string key, string uploadId, CancellationToken ct)
        => _localFallback.AbortMultipartUploadAsync(key, uploadId, ct);

    public Task<List<PartInfo>> ListUploadedPartsAsync(string key, string uploadId, CancellationToken ct)
        => _localFallback.ListUploadedPartsAsync(key, uploadId, ct);

    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        var exists = await _client.BucketExistsAsync(new BucketExistsArgs()
            .WithBucket(_options.BucketName), ct);
        if (exists)
        {
            return;
        }

        await _client.MakeBucketAsync(new MakeBucketArgs()
            .WithBucket(_options.BucketName), ct);
    }
}