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
        // assembly (bin/{config}/net10.0/App_Data/media) để không phụ thuộc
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

    public Task<PartUploadInfo> GetPartUploadUrlAsync(string key, string uploadId, int partNumber, Guid sessionId, CancellationToken ct)
        => Task.FromResult(new PartUploadInfo
        {
            UploadId = uploadId,
            PartNumber = partNumber,
            UploadUrl = $"/api/media/large-upload/{sessionId}/parts/{partNumber}"
        });

    public async Task<string> UploadPartAsync(string key, string uploadId, int partNumber, Stream content, long sizeBytes, CancellationToken ct)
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
    /// Merge vào file tạm để dung lượng video lớn không phải nằm đồng thời trong RAM.
    /// </summary>
    public async Task<Stream> MergePartsAsync(string key, string uploadId, List<PartETag> parts, CancellationToken ct)
    {
        var ordered = parts.OrderBy(p => p.PartNumber).ToList();
        var dir = PartDirectory(key, uploadId);
        var mergedPath = Path.Combine(dir, "merged.tmp");
        try
        {
            await using (var merged = new FileStream(
                mergedPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                foreach (var part in ordered)
                {
                    ct.ThrowIfCancellationRequested();
                    var partPath = PartPath(key, uploadId, part.PartNumber);
                    if (!File.Exists(partPath))
                    {
                        throw new InvalidOperationException($"Part {part.PartNumber} is missing.");
                    }

                    await using var input = new FileStream(
                        partPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        bufferSize: 81920,
                        options: FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await input.CopyToAsync(merged, ct);
                }

                await merged.FlushAsync(ct);
            }

            // The returned stream owns the temporary file and removes it on disposal.
            // It remains seekable because CompleteMultipartUploadAsync rewinds it before copying.
            return new FileStream(
                mergedPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 81920,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        }
        catch
        {
            if (File.Exists(mergedPath)) File.Delete(mergedPath);
            throw;
        }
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
        // Keys must be non-empty and within reasonable length.
        if (string.IsNullOrWhiteSpace(key))
            throw new ValidationException(message: "Invalid storage key: key is empty.");
        if (key.Length > 1024)
            throw new ValidationException(message: "Invalid storage key: key exceeds maximum length.");

        // Reject absolute paths - keys are relative paths within the storage root.
        if (Path.IsPathRooted(key))
            throw new ValidationException(message: "Invalid storage key: absolute paths are not allowed.");

        // Reject parent directory traversal attempts, including URL-encoded variants.
        if (ContainsTraversal(key))
            throw new ValidationException(message: "Invalid storage key: path traversal not allowed.");

        // Reject control characters and invalid filesystem characters.
        // Include Windows-specific invalid chars and reserved characters.
        if (key.Any(c => char.IsControl(c) || "\\:%<>\"|?*".Contains(c)))
            throw new ValidationException(message: "Invalid storage key: contains invalid characters.");

        // Validate each path component.
        // Reject empty components (//), current directory (.), parent directory (..),
        // and components ending with '.' or space (Windows reserved names).
        foreach (var part in key.Split('/'))
        {
            if (part.Length == 0)
                throw new ValidationException(message: "Invalid storage key: empty path component.");
            if (part is "." or "..")
                throw new ValidationException(message: "Invalid storage key: path traversal not allowed.");
            if (part.EndsWith('.') || part.EndsWith(' '))
                throw new ValidationException(message: "Invalid storage key: invalid path component.");
        }

        // Normalize the path and verify it stays within the storage root.
        var normalizedKey = key.Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(_resolvedRoot, normalizedKey));

        // Build the canonical boundary path for comparison.
        var boundary = Path.EndsInDirectorySeparator(_resolvedRoot)
            ? _resolvedRoot : _resolvedRoot + Path.DirectorySeparatorChar;

        // Use OS-appropriate comparison: case-sensitive on Unix, case-insensitive on Windows.
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!path.StartsWith(boundary, comparison))
            throw new ValidationException(message: "Invalid storage key: path escapes storage root.");

        // Check for symlinks/junctions in the path ancestry.
        // GetFullPath alone does not resolve symbolic links, so we must
        // explicitly check each ancestor directory for reparse points.
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new ValidationException(message: "Storage links are not allowed.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    /// <summary>
    /// Checks for path traversal sequences in the key, including URL-encoded variants
    /// that might bypass simple string checks. Keys are not URL-decoded, so we check
    /// for encoded sequences that would resolve to traversal after decoding.
    /// </summary>
    private static bool ContainsTraversal(string key)
    {
        // Check for literal .. sequences
        if (key.Contains("..")) return true;

        // Check for common URL-encoded traversal sequences.
        // These would resolve to .., /, or \ after URL decoding.
        // We check before any decoding happens to prevent bypass.
        var lower = key.ToLowerInvariant();

        // URL-encoded: %2e%2e (..), %2e%2e%2f (../), %2e%2e%5c (..\\)
        // Double-encoded: %252e%252e (..)
        // %c0%ae (overlong UTF-8 encoding of .)
        // Various mixed case encodings
        var encodedPatterns = new[]
        {
            "%2e%2e", "%2E%2E", "%2e%2E", "%2E%2e",           // URL-encoded ..
            "%252e%252e", "%252E%25E", "%252e%25E", "%25E%252e", // Double-encoded
            "%c0%ae", "%c0%AE", "%C0%ae", "%C0%AE",           // Overlong UTF-8 .
            "%e0%40%ae",                                        // Overlong UTF-8 .
            "..%2f", "..%5c",                                   // Mixed encoding
            "%2e%2e/", "%2e%2e\\",                             // Encoded with separator
        };

        foreach (var pattern in encodedPatterns)
        {
            if (lower.Contains(pattern.ToLowerInvariant()))
                return true;
        }

        // Check for backslash variations that could be path separators
        // on some platforms.
        if (key.Contains('\\'))
            return true;

        return false;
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
