using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Api.Controllers;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Infrastructure.Storage.Local;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Api;

/// <summary>
/// <c>GET /api/media/{id}/download</c> redirect ảnh catalog công khai sang presigned URL
/// (MinIO) để API không proxy bytes.
///
/// <para>Bốn điều phải giữ: (1) chỉ ảnh đã qua chính sách public mới redirect, (2) Local
/// — provider không phát URL cho người xem anonymous — vẫn stream, (3) media private giữ
/// nguyên kiểm tra chủ sở hữu/tổ chức, (4) asset không hợp lệ hoặc đã xoá không bao giờ
/// redirect.</para>
/// </summary>
public sealed class PublicImageRedirectTests : IDisposable
{
    private const string PresignedUrl =
        "https://minio.example/ticketing-media/catalog/2026/10/abc.png?X-Amz-Signature=deadbeef";

    private static readonly byte[] PngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "media-redirect-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _eventId = Guid.NewGuid();
    private readonly FakeCurrentUser _user = new();
    private readonly FakeMediaRepository _repository = new();
    private readonly FakePublicCatalogEventReader _catalog = new();
    private readonly FakeOrgPermissionEvaluator _permissions = new();
    private readonly TestHttpContextAccessor _httpContextAccessor = new();
    private MediaService? _service;

    public PublicImageRedirectTests() => _permissions.Granted.Add(MediaPermissions.UploadOrg);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task PublicCatalogImage_OnMinio_RedirectsToPresignedUrl()
    {
        var storage = new FakeStorageProvider { PresignedDownloadUrl = PresignedUrl };
        var controller = CreateController(storage);
        var asset = await SeedAsync(_eventId);
        _catalog.PublicEventIds.Add(_eventId);
        Anonymous();

        var result = await controller.Download(asset.Id);

        var redirect = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(StatusCodes.Status302Found, redirect.StatusCode);
        Assert.Equal(PresignedUrl, controller.Response.Headers.Location);
        // URL có chữ ký và sống ngắn: không cache lâu hơn hạn, không báo lại qua Referer.
        Assert.Equal("no-store", controller.Response.Headers.CacheControl);
        Assert.Equal("no-referrer", controller.Response.Headers["Referrer-Policy"]);
        // Trọng tâm của đợt tối ưu: API không đọc byte nào của ảnh.
        Assert.Equal(0, storage.GetCount);
    }

    [Fact]
    public async Task PublicCatalogImage_OnLocalProvider_KeepsStreaming()
    {
        // Local phát URL ký nội bộ còn đòi chủ sở hữu đã đăng nhập, nên đẩy URL đó cho
        // khách anonymous sẽ vừa hỏng vừa lộ storage key: phải stream như cũ.
        var storage = CreateLocalProvider();
        var controller = CreateController(storage);
        var asset = await SeedAsync(_eventId);
        _catalog.PublicEventIds.Add(_eventId);
        Anonymous();

        var result = await controller.Download(asset.Id);

        var file = Assert.IsType<FileStreamResult>(result);
        Assert.False(controller.Response.Headers.ContainsKey("Location"));
        using var ms = new MemoryStream();
        await file.FileStream.CopyToAsync(ms);
        Assert.Equal(PngBytes, ms.ToArray());
    }

    [Fact]
    public async Task PrivateImage_NeverRedirects_AndStillRequiresAuthorization()
    {
        var storage = new FakeStorageProvider { PresignedDownloadUrl = PresignedUrl };
        var controller = CreateController(storage);
        var asset = await SeedAsync(_eventId);
        // Event chưa publish → ảnh không công khai dù Visibility = "Public", OwnerModule = "Catalog".
        Anonymous();

        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.Download(asset.Id));

        Assert.False(controller.Response.Headers.ContainsKey("Location"));
        Assert.Equal(0, storage.GetCount);
    }

    [Fact]
    public async Task PrivateImage_OwnerStillGetsStream_NotRedirect()
    {
        var storage = new FakeStorageProvider { PresignedDownloadUrl = PresignedUrl };
        var controller = CreateController(storage);
        var asset = await SeedAsync(_eventId);

        var result = await controller.Download(asset.Id);

        Assert.IsType<FileStreamResult>(result);
        Assert.False(controller.Response.Headers.ContainsKey("Location"));
        Assert.Equal(1, storage.GetCount);
    }

    [Fact]
    public async Task DeletedAsset_DoesNotRedirect()
    {
        var storage = new FakeStorageProvider { PresignedDownloadUrl = PresignedUrl };
        var controller = CreateController(storage);
        var asset = await SeedAsync(_eventId);
        _catalog.PublicEventIds.Add(_eventId);
        await _service!.DeleteAsync(asset.Id);
        Anonymous();

        var result = await controller.Download(asset.Id);

        Assert.Equal(StatusCodes.Status404NotFound,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
        Assert.False(controller.Response.Headers.ContainsKey("Location"));
        Assert.Equal(0, storage.GetCount);
    }

    [Fact]
    public async Task UnknownAsset_DoesNotRedirect()
    {
        var storage = new FakeStorageProvider { PresignedDownloadUrl = PresignedUrl };
        var controller = CreateController(storage);
        Anonymous();

        var result = await controller.Download(Guid.NewGuid());

        Assert.Equal(StatusCodes.Status404NotFound,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
        Assert.False(controller.Response.Headers.ContainsKey("Location"));
        Assert.Equal(0, storage.GetCount);
    }

    [Fact]
    public async Task OnlyAssetsThePublicPolicyAllows_Redirect()
    {
        var storage = new FakeStorageProvider { PresignedDownloadUrl = PresignedUrl };
        var service = CreateService(storage);

        var publicImage = await SeedAsync(_eventId);
        _catalog.PublicEventIds.Add(_eventId);
        Assert.Equal(PresignedUrl, await service.GetPublicDownloadRedirectUrlAsync(publicImage.Id));

        // Visibility = "Public" + Ready + Image, nhưng event chưa publish.
        var unpublishedImage = await SeedAsync(Guid.NewGuid());
        Assert.Null(await service.GetPublicDownloadRedirectUrlAsync(unpublishedImage.Id));

        // Event public nhưng tài sảu không phải ảnh.
        await using (var pdf = new MemoryStream("%PDF-1.4 test"u8.ToArray()))
        {
            var document = await _service!.CreateDirectUploadAsync(new DirectUploadCommand
            {
                OwnerModule = "Catalog",
                OwnerEntityId = _eventId,
                OrganizationId = _organizationId,
                FileName = "policy.pdf",
                ContentType = "application/pdf",
                SizeBytes = pdf.Length,
                Content = pdf
            });
            Assert.Null(await service.GetPublicDownloadRedirectUrlAsync(document.Id));
        }

        // Provider không phát URL cho người xem anonymous thì không redirect.
        var localService = CreateService(CreateLocalProvider());
        var localAsset = await SeedAsync(_eventId);
        Assert.Null(await localService.GetPublicDownloadRedirectUrlAsync(localAsset.Id));
    }

    // ===== harness =====

    /// <summary>Phải ghi đủ tên: <c>Options</c> trong test project bị che bởi namespace
    /// <c>Ticketing.Media.Options</c>.</summary>
    private static Microsoft.Extensions.Options.IOptions<T> Opt<T>(T value)
        where T : class
        => Microsoft.Extensions.Options.Options.Create(value);

    private LocalStorageProvider CreateLocalProvider() => new(
        Opt(new MediaModuleOptions
        {
            StorageProvider = "Local",
            Local = new LocalStorageOptions { RootPath = _root }
        }),
        new LocalStorageUrlSigner(new EphemeralDataProtectionProvider()));

    private MediaController CreateController(IStorageProvider storage)
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["X-Organization-Id"] = _organizationId.ToString();
        _httpContextAccessor.HttpContext = http;
        return new MediaController(
            CreateService(storage), storage, _user, NullLogger<MediaController>.Instance,
            _repository, new LocalStorageUrlSigner(new EphemeralDataProtectionProvider()), _permissions)
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private MediaService CreateService(IStorageProvider storage)
    {
        var options = Opt(new MediaModuleOptions
        {
            StorageProvider = storage is LocalStorageProvider ? "Local" : "MinIO",
            Local = new LocalStorageOptions { RootPath = _root },
            MinIO = new MinioOptions { BucketName = "ticketing-media", PresignedUrlExpiryMinutes = 15 }
        });
        _service = new MediaService(
            storage, new ImageProcessingService(), _repository, _catalog,
            new FakeUploadSessionRepository(), _user, new FakeOutboxRepository(), new FakeRabbitMqPublisher(),
            options, NullLogger<MediaService>.Instance, _permissions, _httpContextAccessor,
            new FakeMediaReferenceReader());
        return _service;
    }

    /// <summary>Upload trực tiếp bằng chính service dưới test (direct upload ⇒ Ready ngay).</summary>
    private Task<MediaAsset> SeedAsync(Guid eventId)
        => _service!.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OwnerEntityId = eventId,
            OrganizationId = _organizationId,
            FileName = "banner.png",
            ContentType = "image/png",
            SizeBytes = PngBytes.Length,
            Content = new MemoryStream(PngBytes)
        });

    private void Anonymous()
    {
        _user.IsAuthenticated = false;
        _user.UserId = null;
    }

    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}