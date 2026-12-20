using Microsoft.Extensions.Options;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Infrastructure.Storage.Local;
using Ticketing.Media.Options;
using Xunit;

namespace Ticketing.Media.Tests.Infrastructure;

/// <summary>
/// Integration-style tests cho LocalStorageProvider — ghi/đọc/xoá file thật
/// trong temp directory, bao gồm chunked flow (init → upload parts → merge).
/// </summary>
public class LocalStorageProviderTests : IDisposable
{
    private readonly string _root;
    private readonly LocalStorageProvider _provider;

    public LocalStorageProviderTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "media-tests-" + Guid.NewGuid().ToString("N"));
        var options = new MediaModuleOptions
        {
            StorageProvider = "Local",
            Local = new LocalStorageOptions { RootPath = _root }
        };
        _provider = new LocalStorageProvider(
            Microsoft.Extensions.Options.Options.Create(options),
            new LocalStorageUrlSigner(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
    }

    [Fact]
    public async Task Save_Then_Get_ReturnsSameBytes()
    {
        var key = "cat/2026/08/sample.png";
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };

        await _provider.SaveAsync(key, new MemoryStream(bytes), "image/png", CancellationToken.None);
        await using var loaded = await _provider.GetAsync(key, CancellationToken.None);

        using var ms = new MemoryStream();
        await loaded.CopyToAsync(ms);
        Assert.Equal(bytes, ms.ToArray());
    }

    [Fact]
    public async Task Delete_RemovesFile()
    {
        var key = "cat/2026/08/todelete.txt";
        await _provider.SaveAsync(key, new MemoryStream(new byte[] { 1, 2, 3 }), "text/plain", CancellationToken.None);

        await _provider.DeleteAsync(key, CancellationToken.None);

        await Assert.ThrowsAsync<FileNotFoundException>(() => _provider.GetAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task ChunkedFlow_InitUploadPartsComplete_ProducesFinalObject()
    {
        var key = "cat/2026/08/big.bin";
        var uploadId = await _provider.InitiateMultipartUploadAsync(key, "application/octet-stream", CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(uploadId));

        // 3 parts
        var part1 = new byte[] { 1, 2, 3 };
        var part2 = new byte[] { 4, 5, 6 };
        var part3 = new byte[] { 7, 8, 9 };

        var e1 = await _provider.UploadPartAsync(key, uploadId, 1, new MemoryStream(part1), part1.Length, CancellationToken.None);
        var e2 = await _provider.UploadPartAsync(key, uploadId, 2, new MemoryStream(part2), part2.Length, CancellationToken.None);
        var e3 = await _provider.UploadPartAsync(key, uploadId, 3, new MemoryStream(part3), part3.Length, CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(e1));
        Assert.False(string.IsNullOrWhiteSpace(e2));
        Assert.False(string.IsNullOrWhiteSpace(e3));

        // List uploaded parts
        var parts = await _provider.ListUploadedPartsAsync(key, uploadId, CancellationToken.None);
        Assert.Equal(3, parts.Count);
        Assert.Equal(1, parts[0].PartNumber);
        Assert.Equal(2, parts[1].PartNumber);
        Assert.Equal(3, parts[2].PartNumber);

        // Complete
        var etags = new List<PartETag>
        {
            new() { PartNumber = 1, ETag = e1 },
            new() { PartNumber = 2, ETag = e2 },
            new() { PartNumber = 3, ETag = e3 }
        };
        var resultKey = await _provider.CompleteMultipartUploadAsync(key, uploadId, etags, CancellationToken.None);
        Assert.Equal(key, resultKey);

        // Verify merged content
        await using var stream = await _provider.GetAsync(key, CancellationToken.None);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, ms.ToArray());
    }

    [Fact]
    public async Task MergeParts_UsesTemporaryFileAndDeletesItWhenDisposed()
    {
        var key = "cat/2026/08/merged.bin";
        var uploadId = await _provider.InitiateMultipartUploadAsync(key, "application/octet-stream", CancellationToken.None);
        var first = new byte[] { 1, 2, 3 };
        var second = new byte[] { 4, 5, 6 };
        var firstTag = await _provider.UploadPartAsync(key, uploadId, 1, new MemoryStream(first), first.Length, CancellationToken.None);
        var secondTag = await _provider.UploadPartAsync(key, uploadId, 2, new MemoryStream(second), second.Length, CancellationToken.None);

        var merged = await _provider.MergePartsAsync(key, uploadId,
        [
            new PartETag { PartNumber = 2, ETag = secondTag },
            new PartETag { PartNumber = 1, ETag = firstTag }
        ], CancellationToken.None);
        var mergedFile = Assert.IsType<FileStream>(merged);
        var mergedPath = mergedFile.Name;
        Assert.True(File.Exists(mergedPath));
        Assert.True(mergedFile.CanSeek);

        using var result = new MemoryStream();
        await mergedFile.CopyToAsync(result);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, result.ToArray());

        await mergedFile.DisposeAsync();
        Assert.False(File.Exists(mergedPath));
    }

    [Fact]
    public async Task UploadPart_NonSeekableStream_DoesNotRequireLength()
    {
        var key = "cat/2026/08/nonseek.bin";
        var uploadId = await _provider.InitiateMultipartUploadAsync(key, "application/octet-stream", CancellationToken.None);
        var bytes = new byte[] { 1, 2, 3 };

        var etag = await _provider.UploadPartAsync(key, uploadId, 1, new NonSeekableStream(bytes), bytes.Length, CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(etag));
    }

    [Fact]
    public async Task Abort_RemovesPartDirectory()
    {
        var key = "cat/2026/08/abort.bin";
        var uploadId = await _provider.InitiateMultipartUploadAsync(key, "application/octet-stream", CancellationToken.None);
        await _provider.UploadPartAsync(key, uploadId, 1, new MemoryStream(new byte[] { 1 }), 1, CancellationToken.None);

        await _provider.AbortMultipartUploadAsync(key, uploadId, CancellationToken.None);

        var parts = await _provider.ListUploadedPartsAsync(key, uploadId, CancellationToken.None);
        Assert.Empty(parts);
    }

    [Fact]
    public async Task Complete_MissingPart_Throws()
    {
        var key = "cat/2026/08/missing.bin";
        var uploadId = await _provider.InitiateMultipartUploadAsync(key, "application/octet-stream", CancellationToken.None);
        await _provider.UploadPartAsync(key, uploadId, 1, new MemoryStream(new byte[] { 1 }), 1, CancellationToken.None);

        var etags = new List<PartETag>
        {
            new() { PartNumber = 1, ETag = "e1" },
            new() { PartNumber = 2, ETag = "e2" } // missing on disk
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _provider.CompleteMultipartUploadAsync(key, uploadId, etags, CancellationToken.None));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }
}
