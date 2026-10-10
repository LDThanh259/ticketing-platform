using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Api.Controllers;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Infrastructure.Storage.Local;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Infrastructure;

public sealed class LocalStorageSecurityTests : IDisposable
{
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "media-security-" + Guid.NewGuid().ToString("N"));
    private readonly EphemeralDataProtectionProvider _protection = new();
    private readonly FakeCurrentUser _user = new();
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly FakeMediaRepository _repository = new();
    private readonly LocalStorageUrlSigner _signer;
    private readonly LocalStorageProvider _storage;
    private readonly MediaService _service;
    private readonly MediaController _controller;
    private readonly FakeOrgPermissionEvaluator _permissions;
    private const string Key = "catalog/2026/09/document.pdf";

    public LocalStorageSecurityTests()
    {
        _signer = new(_protection);
        var options = Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions
        {
            StorageProvider = "Local", Local = new() { RootPath = Path.Combine(_sandbox, "media") }
        });
        _storage = new(options, _signer);
        // Đường ghi (CreateUploadIntent, InternalUpload) hỏi Identity trước mọi side
        // effect; các test này thiên về an toàn đường dẫn/URL nên cấp sẵn quyền tải lên.
        _permissions = new FakeOrgPermissionEvaluator();
        _permissions.Granted.Add(MediaPermissions.UploadOrg);
        _service = new(_storage, new ImageProcessingService(), _repository, new FakePublicCatalogEventReader(),
            new FakeUploadSessionRepository(),
            _user, new FakeOutboxRepository(), new FakeRabbitMqPublisher(), options,
            NullLogger<MediaService>.Instance, _permissions);
        _controller = new(_service, _storage, _user, NullLogger<MediaController>.Instance, _repository, _signer, _permissions);
        _controller.ControllerContext = new() { HttpContext = new DefaultHttpContext() };
        _controller.HttpContext.Request.Headers["X-Organization-Id"] = _organizationId.ToString();
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("../media-backup/outside.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("%2e%2e%2foutside.txt")]
    [InlineData("%252e%252e%252foutside.txt")]
    [InlineData("..%5coutside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData("folder\\file.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("C:relative.txt")]
    [InlineData("\\\\server\\share\\file")]
    [InlineData("a//file")]
    [InlineData("a/./file")]
    [InlineData("a/.. /file")]
    [InlineData("a/file:stream")]
    [InlineData("")]
    public async Task InvalidKeys_CannotReadWriteDeleteOrSign(string key)
    {
        await Assert.ThrowsAsync<ValidationException>(() => _storage.SaveAsync(key, new MemoryStream([1]), "text/plain", default));
        await Assert.ThrowsAsync<ValidationException>(() => _storage.GetAsync(key, default));
        await Assert.ThrowsAsync<ValidationException>(() => _storage.DeleteAsync(key, default));
        await Assert.ThrowsAsync<ValidationException>(() => _storage.GetPresignedUploadUrlAsync(key, TimeSpan.FromMinutes(1), default));
        await Assert.ThrowsAsync<ValidationException>(() => _storage.GetPresignedDownloadUrlAsync(key, TimeSpan.FromMinutes(1), default));
        Assert.False(Directory.Exists(_sandbox));
    }

    [Fact]
    public async Task PrefixCollision_DoesNotTouchExistingSiblingFile()
    {
        var sibling = Path.Combine(_sandbox, "media-backup");
        Directory.CreateDirectory(sibling);
        var outside = Path.Combine(sibling, "outside.txt");
        await File.WriteAllTextAsync(outside, "untouched");
        foreach (var key in new[] { "../media-backup/outside.txt", outside })
        {
            await Assert.ThrowsAsync<ValidationException>(() => _storage.GetAsync(key, default));
            await Assert.ThrowsAsync<ValidationException>(() => _storage.SaveAsync(key, new MemoryStream([9]), "text/plain", default));
        }
        Assert.Equal("untouched", await File.ReadAllTextAsync(outside));
    }

    [Fact]
    public async Task SymlinkDirectory_CannotReadOrWriteOutsideRoot()
    {
        var root = Path.Combine(_sandbox, "media");
        var outside = Path.Combine(_sandbox, "outside");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        await File.WriteAllTextAsync(Path.Combine(outside, "secret"), "untouched");
        var link = Path.Combine(root, "link");
        if (OperatingSystem.IsWindows())
        {
            // Junctions exercise ReparsePoint protection without Windows symlink privileges.
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/c mklink /J \"{link}\" \"{outside}\"",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using var process = System.Diagnostics.Process.Start(start)!;
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, outside);
        try
        {
            await Assert.ThrowsAsync<ValidationException>(() => _storage.GetAsync("link/secret", default));
            await Assert.ThrowsAsync<ValidationException>(() => _storage.SaveAsync("link/secret", new MemoryStream([9]), "text/plain", default));
            Assert.Equal("untouched", await File.ReadAllTextAsync(Path.Combine(outside, "secret")));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public async Task UploadIntent_ProducesUsableSignedUrl_AndOwnerCanDownload()
    {
        var intent = await _service.CreateUploadIntentAsync(new UploadIntentCommand
        {
            OwnerModule = "Catalog", OrganizationId = _organizationId, FileName = "document.pdf", ContentType = "application/pdf", SizeBytes = 3
        });
        var asset = _repository.Assets[intent.MediaId];
        var uri = new Uri("http://localhost" + intent.UploadUrl);
        Assert.EndsWith(asset.StorageKey, uri.AbsolutePath);
        _controller.Request.Method = "PUT";
        _controller.Request.Body = new MemoryStream([1, 2, 3]);
        Assert.IsType<OkObjectResult>(await _controller.InternalUpload(asset.StorageKey, QueryHelpers.ParseQuery(uri.Query)["token"]));
        asset.MarkReady();
        var download = await _storage.GetPresignedDownloadUrlAsync(asset.StorageKey, TimeSpan.FromMinutes(1), default);
        _controller.Request.Method = "GET";
        var result = Assert.IsType<FileStreamResult>(await _controller.InternalDownload(asset.StorageKey,
            QueryHelpers.ParseQuery(new Uri("http://localhost" + download).Query)["token"]));
        await using var stream = result.FileStream;
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes);
        Assert.Equal(new byte[] { 1, 2, 3 }, bytes.ToArray());
    }

    [Theory]
    [InlineData("missing-token", 401)]
    [InlineData("anonymous", 401)]
    [InlineData("other-owner", 403)]
    [InlineData("tampered-key", 403)]
    [InlineData("tampered-token", 403)]
    [InlineData("expired", 403)]
    [InlineData("wrong-method", 403)]
    [InlineData("wrong-purpose", 403)]
    [InlineData("missing-asset", 404)]
    [InlineData("deleted", 404)]
    [InlineData("ready", 403)]
    [InlineData("traversal", 400)]
    public async Task Upload_DenialsAreSanitized_AndNeverWrite(string scenario, int status)
    {
        var asset = AddAsset();
        string? token = _signer.Sign(Key, "upload", "PUT", TimeSpan.FromMinutes(1));
        var key = Key;
        _controller.Request.Method = "PUT";
        _controller.Request.Body = new MemoryStream([1, 2, 3]);
        switch (scenario)
        {
            case "missing-token": token = null; break;
            case "anonymous": _user.IsAuthenticated = false; break;
            case "other-owner": _user.UserId = Guid.NewGuid(); break;
            case "tampered-key": key += "x"; break;
            case "tampered-token": token = "x" + token[1..]; break;
            case "expired": token = _protection.CreateProtector("Ticketing.Media.LocalStorage.v1", "upload", "PUT")
                .ToTimeLimitedDataProtector().Protect(Key, DateTimeOffset.UtcNow.AddMinutes(-1)); break;
            case "wrong-method": _controller.Request.Method = "GET"; break;
            case "wrong-purpose": token = _signer.Sign(Key, "download", "PUT", TimeSpan.FromMinutes(1)); break;
            case "missing-asset": _repository.Assets.Clear(); break;
            case "deleted": asset.MarkDeleted(); break;
            case "ready": asset.MarkReady(); break;
            case "traversal": key = "../outside"; break;
        }
        AssertError(await _controller.InternalUpload(key, token), status);
        Assert.False(Directory.Exists(_sandbox));
    }

    [Theory]
    [InlineData("missing-asset", 404)]
    [InlineData("missing-object", 404)]
    [InlineData("other-owner", 403)]
    [InlineData("anonymous", 401)]
    [InlineData("pending", 404)]
    [InlineData("wrong-purpose", 403)]
    public async Task Download_DenialsAreSanitized(string scenario, int status)
    {
        var asset = AddAsset();
        if (scenario != "pending") asset.MarkReady();
        if (scenario == "missing-asset") _repository.Assets.Clear();
        if (scenario == "other-owner") _user.UserId = Guid.NewGuid();
        if (scenario == "anonymous") _user.IsAuthenticated = false;
        _controller.Request.Method = "GET";
        var token = _signer.Sign(Key, scenario == "wrong-purpose" ? "upload" : "download", "GET", TimeSpan.FromMinutes(1));
        AssertError(await _controller.InternalDownload(Key, token), status);
    }

    [Fact]
    public async Task AnonymousCannotMintUploadUrl()
    {
        _user.IsAuthenticated = false;
        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.CreateUploadIntentAsync(new UploadIntentCommand
        { OwnerModule = "Catalog", FileName = "document.pdf", ContentType = "application/pdf", SizeBytes = 3 }));
        Assert.Empty(_repository.Assets);
    }

    [Fact]
    public async Task MultipartIdentifierCannotEscapeRoot()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _storage.UploadPartAsync(Key, "../../outside", 1, new MemoryStream([1]), 1, default));
        Assert.False(Directory.Exists(_sandbox));
    }

    [Fact]
    public async Task ConfiguredRootIsCanonicalized_AndUploadRetryRemainsWithinRoot()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions
        { Local = new() { RootPath = Path.Combine(_sandbox, "unused", "..", "media") } });
        var storage = new LocalStorageProvider(options, _signer);
        for (var attempt = 0; attempt < 2; attempt++)
            await storage.SaveAsync(Key, new MemoryStream([1, 2, 3]), "application/pdf", default);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(_sandbox, "media", Key)));
        Assert.False(Directory.Exists(Path.Combine(_sandbox, "unused")));
    }

    [Fact]
    public async Task HttpRouting_PreservesSignedKey_AndRejectsUnsignedOrEncodedTraversal()
    {
        // Keep this minimal route host independent of CI's Development environment,
        // which validates every controller registered by AddControllersAsServices.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(MediaController).Assembly).AddControllersAsServices();
        builder.Services.AddSingleton(_controller);
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            // Request thật qua Kestrel — ControllerContext bị MVC ghi đè mỗi request, nên
            // header tổ chức phải nằm trên wire chứ không set tay ở constructor.
            // Đường internal-upload yêu cầu khớp tổ chức của asset và có quyền tải lên trong đó.
            client.DefaultRequestHeaders.Add("X-Organization-Id", _organizationId.ToString());
            var asset = AddAsset();
            var url = await _storage.GetPresignedUploadUrlAsync(Key, TimeSpan.FromMinutes(1), default);
            using var upload = await client.PutAsync(url, new ByteArrayContent([1, 2, 3]));
            Assert.Equal(System.Net.HttpStatusCode.OK, upload.StatusCode);
            using var unsigned = await client.PutAsync("/api/media/internal-upload/" + Key, new ByteArrayContent([9]));
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unsigned.StatusCode);
            var token = _signer.Sign(Key, "upload", "PUT", TimeSpan.FromMinutes(1));
            using var traversal = await client.PutAsync("/api/media/internal-upload/%252e%252e%252foutside?token=" + token,
                new ByteArrayContent([9]));
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, traversal.StatusCode);
            asset.MarkReady();
            var download = await _storage.GetPresignedDownloadUrlAsync(Key, TimeSpan.FromMinutes(1), default);
            Assert.Equal(new byte[] { 1, 2, 3 }, await client.GetByteArrayAsync(download));
        }
        finally { await app.StopAsync(); }
    }

    private MediaAsset AddAsset()
    {
        // Có CreatedOrganizationId như mọi asset tạo qua MediaService — đường internal-upload
        // hỏi quyền theo đúng tổ chức đó, nên asset legacy không tổ chức sẽ bị từ chối.
        var asset = MediaAsset.New("Catalog", null, "document.pdf", "application/pdf", 3, MediaKind.Document, "Local", Key, _user.UserId, _organizationId);
        _repository.Assets.Add(asset.Id, asset);
        return asset;
    }

    [Fact]
    public async Task InternalUpload_LegacyAssetWithoutOrganization_IsDenied()
    {
        // Asset không có tổ chức thì không có tổ chức để hỏi quyền → fail closed, đúng
        // như EnsureOwnerAsync đã chặn đường đọc của loại asset này.
        var asset = MediaAsset.New("Catalog", null, "document.pdf", "application/pdf", 3, MediaKind.Document, "Local", Key, _user.UserId);
        _repository.Assets.Add(asset.Id, asset);
        _controller.Request.Method = "PUT";
        _controller.Request.Body = new MemoryStream([1, 2, 3]);
        var token = _signer.Sign(Key, "upload", "PUT", TimeSpan.FromMinutes(1));

        AssertError(await _controller.InternalUpload(Key, token), 403);
        Assert.False(Directory.Exists(_sandbox));
    }

    private void AssertError(ActionResult result, int status)
    {
        var error = Assert.IsType<ContentResult>(result);
        Assert.Equal(status, error.StatusCode);
        Assert.Equal("application/problem+json", error.ContentType);
        Assert.DoesNotContain(Key, error.Content);
        Assert.DoesNotContain(_sandbox, error.Content);
        Assert.DoesNotContain("Exception", error.Content);
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandbox)) Directory.Delete(_sandbox, true);
    }
}
