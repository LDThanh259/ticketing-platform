using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Minio;
using Minio.DataModel.Args;
using Microsoft.Extensions.Options;
using Ticketing.Media.Options;
using Ticketing.Media.Application.Abstractions;
using MediaPartETag = Ticketing.Media.Application.Abstractions.PartETag;
using S3PartETag = Amazon.S3.Model.PartETag;

namespace Ticketing.Media.Infrastructure.Storage.Minio;

/// <summary>
/// Minio (S3-compatible) storage.
/// Direct &amp; Presigned: dùng PutObjectAsync / PresignedPutObjectAsync (public API).
/// Chunked: dùng native S3 multipart qua Minio SDK.
/// </summary>
public sealed class MinioStorageProvider : IStorageProvider, IChunkedStorageProvider
{
    private readonly IMinioClient _client;
    private readonly IMinioClient _presigningClient;
    private readonly IAmazonS3 _s3;
    private readonly MinioOptions _options;

    public MinioStorageProvider(IMinioClient client, IOptions<MediaModuleOptions> options)
    {
        _client = client;
        _options = options.Value.MinIO;
        _presigningClient = new MinioClient()
            .WithEndpoint(_options.PublicEndpoint ?? _options.Endpoint)
            .WithCredentials(_options.AccessKey, _options.SecretKey)
            .WithSSL(_options.UseSsl)
            .Build();
        _s3 = new AmazonS3Client(
            new BasicAWSCredentials(_options.AccessKey, _options.SecretKey),
            new AmazonS3Config
            {
                ServiceURL = BuildServiceUrl(_options),
                ForcePathStyle = true,
                UseHttp = !_options.UseSsl,
                AuthenticationRegion = "us-east-1"
            });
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
        return await _presigningClient.PresignedPutObjectAsync(new PresignedPutObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key)
            .WithExpiry((int)expiry.TotalSeconds));
    }

    public async Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        return await _presigningClient.PresignedGetObjectAsync(new PresignedGetObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(key)
            .WithExpiry((int)expiry.TotalSeconds));
    }

    // ---- Chunked: native S3 multipart ----

    public async Task<string> InitiateMultipartUploadAsync(string key, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        var response = await _s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            ContentType = contentType
        }, ct);
        return response.UploadId;
    }

    public Task<PartUploadInfo> GetPartUploadUrlAsync(string key, string uploadId, int partNumber, Guid sessionId, CancellationToken ct)
        => Task.FromResult(new PartUploadInfo
        {
            UploadId = uploadId,
            PartNumber = partNumber,
            UploadUrl = $"/api/media/large-upload/{sessionId}/parts/{partNumber}"
        });

    public async Task<string> UploadPartAsync(string key, string uploadId, int partNumber, Stream content, long sizeBytes, CancellationToken ct)
    {
        await using var buffered = content.CanSeek ? null : await BufferPartAsync(content, sizeBytes, ct);
        var uploadStream = buffered ?? content;
        if (uploadStream.CanSeek)
        {
            uploadStream.Position = 0;
        }

        var response = await _s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            UploadId = uploadId,
            PartNumber = partNumber,
            InputStream = uploadStream,
            PartSize = sizeBytes
        }, ct);
        return response.ETag;
    }

    public async Task<string> CompleteMultipartUploadAsync(string key, string uploadId, List<MediaPartETag> parts, CancellationToken ct)
    {
        await _s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            UploadId = uploadId,
            PartETags = parts.Select(p => new S3PartETag(p.PartNumber, p.ETag)).ToList()
        }, ct);
        return key;
    }

    public Task AbortMultipartUploadAsync(string key, string uploadId, CancellationToken ct)
        => _s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            UploadId = uploadId
        }, ct);

    public Task<List<PartInfo>> ListUploadedPartsAsync(string key, string uploadId, CancellationToken ct)
        => Task.FromResult(new List<PartInfo>());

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

    private static string BuildServiceUrl(MinioOptions options)
    {
        if (options.Endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            options.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return options.Endpoint;
        }

        return $"{(options.UseSsl ? "https" : "http")}://{options.Endpoint}";
    }

    private static async Task<MemoryStream> BufferPartAsync(Stream content, long sizeBytes, CancellationToken ct)
    {
        if (sizeBytes > int.MaxValue)
        {
            throw new InvalidOperationException("Multipart part is too large to buffer.");
        }

        var buffer = new MemoryStream((int)sizeBytes);
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length != sizeBytes)
        {
            throw new InvalidOperationException($"Multipart part size mismatch. Expected {sizeBytes} bytes, got {buffer.Length}.");
        }

        buffer.Position = 0;
        return buffer;
    }
}
