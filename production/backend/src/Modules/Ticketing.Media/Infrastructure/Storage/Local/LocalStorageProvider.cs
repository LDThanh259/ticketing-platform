using Microsoft.Extensions.Options;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Options;

namespace Ticketing.Media.Infrastructure.Storage.Local;

/// <summary>
/// Local file system storage provider. Ghi file vào RootPath/{yyyy}/{MM}/{guid}{ext}.
/// Multipart được mô phỏng bằng cách ghi part vào thư mục tạm rồi ghép file.
/// Local URLs are signed API transfers and also require the authenticated asset owner.
/// </summary>
public sealed class LocalStorageProvider : IStorageProvider, IChunkedStorageProvider
{
    private readonly LocalStorageOptions _options;
    private readonly LocalStorageUrlSigner _signer;
    private readonly string _resolvedRoot;

    public LocalStorageProvider(IOptions<MediaModuleOptions> options, LocalStorageUrlSigner signer)
    {
        _options = options.Value.Local;
        _signer = signer;
        // RootPath tương đối (vd "App_Data/media") được neo vào thư mục chứa
        // assembly (bin/{config}/net9.0/App_Data/media) để không phụ thuộc
        // working directory khi chạy (dotnet run / publish).
        _resolvedRoot = Path.GetFullPath(_options.RootPath, AppContext.BaseDirectory);
    }

    public bool SupportsPresignedUrl => false;

    public async Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        var path = ResolvePath(key);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Phải await copy xong TRƯỚC khi dispose FileStream — nếu không file
        // sẽ bị đóng giữa chừng và ghi ra 0 byte / file lỗi.
        await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            await content.CopyToAsync(fs, ct);
            await fs.FlushAsync(ct);
        }

        return key;
    }

    public Task<Stream> GetAsync(string key, CancellationToken ct)
    {
        var path = ResolvePath(key);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Object not found.");
        }

        return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = ResolvePath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task<string?> GetPresignedUploadUrlAsync(string key, TimeSpan expiry, CancellationToken ct)
        => Task.FromResult<string?>(SignedUrl(key, "upload", "PUT", expiry));

    public Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct)
        => Task.FromResult<string?>(SignedUrl(key, "download", "GET", expiry));

    private string SignedUrl(string key, string purpose, string method, TimeSpan expiry)
    {
        ResolvePath(key);
        var token = _signer.Sign(key, purpose, method, expiry);
        return $"/api/media/internal-{purpose}/{string.Join('/', key.Split('/').Select(Uri.EscapeDataString))}?token={Uri.EscapeDataString(token)}";
    }

    // ---- Chunked (Local): part lưu vào thư mục tạm, ghép khi complete ----

    public Task<string> InitiateMultipartUploadAsync(string key, string contentType, CancellationToken ct)
    {
        var uploadId = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(PartDirectory(key, uploadId));
        return Task.FromResult(uploadId);
    }

    public Task<PartUploadInfo> GetPartUploadUrlAsync(string key, string uploadId, int partNumber, CancellationToken ct)
        => Task.FromResult(new PartUploadInfo
        {
            UploadId = uploadId,
            PartNumber = partNumber,
            UploadUrl = $"/api/media/chunked/{uploadId}/parts/{partNumber}"
        });

    public async Task<string> UploadPartAsync(string key, string uploadId, int partNumber, Stream content, CancellationToken ct)
    {
        var partPath = PartPath(key, uploadId, partNumber);
        var dir = Path.GetDirectoryName(partPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await content.CopyToAsync(fs, ct);
        }

        var etag = ComputeETag(partPath);
        return etag;
    }

    public async Task<string> CompleteMultipartUploadAsync(string key, string uploadId, List<PartETag> parts, CancellationToken ct)
    {
        await using var merged = await MergePartsAsync(key, uploadId, parts, ct);
        var finalPath = ResolvePath(key);
        var finalDir = Path.GetDirectoryName(finalPath);
        if (!string.IsNullOrWhiteSpace(finalDir))
        {
            Directory.CreateDirectory(finalDir);
        }

        await using (var output = new FileStream(finalPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            merged.Position = 0;
            await merged.CopyToAsync(output, ct);
        }

        // Dọn thư mục tạm.
        var dir = PartDirectory(key, uploadId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        return key;
    }

    /// <summary>
    /// Merge các part (đã ghi vào thư mục tạm) thành 1 stream theo thứ tự PartNumber.
    /// Dùng chung bởi Local (ghi ra file cuối) và MinIO (upload lên bucket).
    /// </summary>
    public async Task<Stream> MergePartsAsync(string key, string uploadId, List<PartETag> parts, CancellationToken ct)
    {
        var ordered = parts.OrderBy(p => p.PartNumber).ToList();
        var dir = PartDirectory(key, uploadId);
        var merged = new MemoryStream();

        foreach (var part in ordered)
        {
            var partPath = PartPath(key, uploadId, part.PartNumber);
            if (!File.Exists(partPath))
            {
                throw new InvalidOperationException($"Part {part.PartNumber} is missing.");
            }

            await using var input = new FileStream(partPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await input.CopyToAsync(merged, ct);
        }

        merged.Position = 0;
        return merged;
    }

    public Task AbortMultipartUploadAsync(string key, string uploadId, CancellationToken ct)
    {
        var dir = PartDirectory(key, uploadId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        return Task.CompletedTask;
    }

    public Task<List<PartInfo>> ListUploadedPartsAsync(string key, string uploadId, CancellationToken ct)
    {
        var dir = PartDirectory(key, uploadId);
        if (!Directory.Exists(dir))
        {
            return Task.FromResult(new List<PartInfo>());
        }

        var parts = Directory.GetFiles(dir, "*.part")
            .Select(path =>
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var number = int.TryParse(name, out var n) ? n : 0;
                var info = new FileInfo(path);
                return new PartInfo
                {
                    PartNumber = number,
                    SizeBytes = info.Length,
                    LastModified = info.LastWriteTimeUtc
                };
            })
            .OrderBy(p => p.PartNumber)
            .ToList();
        return Task.FromResult(parts);
    }

    internal string ResolvePath(string key)
    {
        // Keys use '/' on every OS. Reject encoded input rather than decode it twice.
        if (string.IsNullOrWhiteSpace(key) || key.Length > 1024 ||
            Path.IsPathRooted(key) || key.Any(c => char.IsControl(c) || "\\:%<>\"|?*".Contains(c)) ||
            key.Split('/').Any(p => p.Length == 0 || p is "." or ".." || p.EndsWith('.') || p.EndsWith(' ')))
            throw new ValidationException(message: "Invalid storage key.");

        var path = Path.GetFullPath(Path.Combine(_resolvedRoot, key.Replace('/', Path.DirectorySeparatorChar)));
        var boundary = Path.EndsInDirectorySeparator(_resolvedRoot)
            ? _resolvedRoot : _resolvedRoot + Path.DirectorySeparatorChar;
        if (!path.StartsWith(boundary, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new ValidationException(message: "Invalid storage key.");

        // Check root ancestors too; GetFullPath alone does not resolve filesystem links.
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new ValidationException(message: "Storage links are not allowed.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    private string PartDirectory(string key, string uploadId)
    {
        ResolvePath(key);
        if (!Guid.TryParseExact(uploadId, "N", out _))
            throw new ValidationException(message: "Invalid upload identifier.");
        return ResolvePath($".parts/{uploadId}");
    }

    private string PartPath(string key, string uploadId, int partNumber)
    {
        PartDirectory(key, uploadId);
        if (partNumber <= 0) throw new ValidationException(message: "Invalid part number.");
        return ResolvePath($".parts/{uploadId}/{partNumber:D5}.part");
    }

    private static string ComputeETag(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(fs);
        return Convert.ToHexString(hash);
    }
}
