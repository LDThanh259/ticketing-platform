using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Infrastructure.Storage.Local;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.PublicDiscovery;

/// <summary>
/// Public discovery cần đọc ảnh banner/logo của event đã Publish mà không cần
/// đăng nhập: anonymous read phải cho phép asset ảnh trạng thái Ready.
/// </summary>
public sealed class PublicMediaReadTests
{
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "media-public-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCurrentUser _user = new();
    private readonly FakeMediaRepository _repository = new();
    private readonly FakeStorageProvider _storage = new();
    private readonly FakePublicCatalogEventReader _publicCatalogEventReader = new();
    private readonly FakeMediaReferenceReader _mediaReferenceReader = new();
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly TestHttpContextAccessor _httpContextAccessor = new();
    private readonly MediaService _service;

    public PublicMediaReadTests()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions { StorageProvider = "Local" });
        // Đường ghi giờ hỏi Identity; các test này chỉ quan tâm đường đọc công khai nên
        // cấp sẵn quyền tải lên cho tổ chức của test.
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.Granted.Add(MediaPermissions.UploadOrg);
        _service = new MediaService(
            _storage, new ImageProcessingService(), _repository, _publicCatalogEventReader,
            new FakeUploadSessionRepository(),
            _user, new FakeOutboxRepository(), new FakeRabbitMqPublisher(), options, NullLogger<MediaService>.Instance,
            permissions, _httpContextAccessor, _mediaReferenceReader);
    }

    private async Task<MediaAsset> SeedReadyImageAsync(bool authenticated = true, Guid? organizationId = null, string ownerModule = "Catalog", Guid? ownerEntityId = null)
    {
        var effectiveOrganizationId = organizationId ?? _organizationId;
        _httpContextAccessor.HttpContext = new DefaultHttpContext();
        _httpContextAccessor.HttpContext.Request.Headers["X-Organization-Id"] = effectiveOrganizationId.ToString();
        _user.IsAuthenticated = authenticated;
        _user.UserId = authenticated ? Guid.NewGuid() : null;
        await using var png = new MemoryStream(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        var asset = await _service.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = ownerModule,
            OwnerEntityId = ownerEntityId ?? _publicEventId,
            OrganizationId = effectiveOrganizationId,
            FileName = "banner.png",
            ContentType = "image/png",
            SizeBytes = png.Length,
            Content = png
        });
        return asset; // Direct upload marks Ready synchronously.
    }

    private readonly Guid _publicEventId = Guid.NewGuid();

    [Fact]
    public async Task AnonymousUser_CanReadReadyImageAsset()
    {
        var asset = await SeedReadyImageAsync();
        _publicCatalogEventReader.PublicEventIds.Add(_publicEventId);
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await using var stream = await _service.OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task AnonymousUser_CanReadExplicitlyPublishedMapImageForPublicAssignedMapVenue()
    {
        var venueId = Guid.NewGuid();
        var mapVersionId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: venueId);
        asset.MarkPublicMapImage(mapVersionId);
        _publicCatalogEventReader.PublicMapVersionIds.Add((venueId, mapVersionId, asset.Id));
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await using var stream = await _service.OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task AnonymousUser_CanReadMapImageReferencedByAnyPublicVersion()
    {
        var venueId = Guid.NewGuid();
        var publicVersionId = Guid.NewGuid();
        var newerDraftVersionId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: venueId);
        asset.MarkPublicMapImage(newerDraftVersionId);
        _publicCatalogEventReader.PublicMapVersionIds.Add((venueId, publicVersionId, asset.Id));
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await using var stream = await _service.OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task AnonymousUser_CannotReadMarkedMapImageWithoutPublicAssignment()
    {
        var venueId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: venueId);
        asset.MarkPublicMapImage(Guid.NewGuid());
        _publicCatalogEventReader.PublicMapVenueIds.Add(venueId);
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task AnonymousUser_CannotReadMapImageWhenAnyAuthorizationIdIsWrong()
    {
        var venueId = Guid.NewGuid();
        var mapVersionId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: venueId);
        asset.MarkPublicMapImage(mapVersionId);
        _publicCatalogEventReader.PublicMapVersionIds.Add((Guid.NewGuid(), Guid.NewGuid(), asset.Id));
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task ReferencedMapImage_CannotBeSoftDeleted()
    {
        var venueId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: venueId);
        asset.MarkPublicMapImage(Guid.NewGuid());
        _mediaReferenceReader.ReferencedMediaIds.Add(asset.Id);

        await Assert.ThrowsAsync<ConflictException>(() => _service.DeleteAsync(asset.Id));
        Assert.Equal(MediaStatus.Ready, (await _repository.GetByIdAsync(asset.Id))!.Status);
    }

    [Fact]
    public async Task AnonymousUser_CannotReadDraftMapImageEvenWhenVenueHasPublicShow()
    {
        var venueId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: venueId);
        _publicCatalogEventReader.PublicMapVenueIds.Add(venueId);
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task AnonymousUser_CannotReadMapImageForPrivateVenue()
    {
        var asset = await SeedReadyImageAsync(ownerModule: "MapDefinition", ownerEntityId: Guid.NewGuid());
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }
    [Fact]
    public async Task ResizedPublicImage_IsGeneratedOnceAsWebpThenReadFromStorage()
    {
        var asset = await SeedReadyImageAsync();
        _publicCatalogEventReader.PublicEventIds.Add(_publicEventId);
        _user.IsAuthenticated = false;
        _user.UserId = null;

        var first = await _service.OpenPublicResizedImageAsync(asset.Id, 480);
        Assert.NotNull(first);
        Assert.Equal("image/webp", first.Value.ContentType);
        var variantKey = $"{asset.StorageKey}.w480.webp";
        Assert.True(_storage.Objects.ContainsKey(variantKey));
        await first.Value.Stream.DisposeAsync();

        _storage.Objects[variantKey] = [1, 2, 3];
        var second = await _service.OpenPublicResizedImageAsync(asset.Id, 480);
        Assert.NotNull(second);
        using var copy = new MemoryStream();
        await second.Value.Stream.CopyToAsync(copy);
        Assert.Equal([1, 2, 3], copy.ToArray());
    }

    [Fact]
    public async Task ResizedPublicImage_RejectsPrivateAssetsAndUnlistedWidths()
    {
        var asset = await SeedReadyImageAsync();
        _user.IsAuthenticated = false;
        _user.UserId = null;

        Assert.Null(await _service.OpenPublicResizedImageAsync(asset.Id, 480));

        _publicCatalogEventReader.PublicEventIds.Add(_publicEventId);
        Assert.Null(await _service.OpenPublicResizedImageAsync(asset.Id, 333));
        Assert.DoesNotContain(_storage.Objects.Keys, key => key.EndsWith(".webp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnonymousUser_CannotReadPrivateImageAsset()
    {
        var asset = await SeedReadyImageAsync();
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task AnonymousUser_CannotReadDocumentAsset()
    {
        var asset = await SeedReadyImageAsync();
        await using var pdf = new MemoryStream("%PDF-1.4 test"u8.ToArray());
        var document = await _service.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            FileName = "policy.pdf",
            ContentType = "application/pdf",
            SizeBytes = pdf.Length,
            Content = pdf
        });
        _user.IsAuthenticated = false;
        _user.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => _service.OpenAssetStreamAsync(document.Id));
    }

    [Fact]
    public async Task AnonymousUser_CannotReadDeletedAsset()
    {
        var asset = await SeedReadyImageAsync();
        await _service.DeleteAsync(asset.Id);
        _user.IsAuthenticated = false;
        _user.UserId = null;

        Assert.Null(await _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task AuthenticatedOwner_StillReadsReadyImageAsset()
    {
        var asset = await SeedReadyImageAsync();

        Assert.NotNull(await _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task OtherUser_CannotReadAssetWithoutGlobalPermission()
    {
        var asset = await SeedReadyImageAsync();
        _user.UserId = Guid.NewGuid();

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task PrivateAsset_RequiresMatchingOrganization()
    {
        var organizationId = Guid.NewGuid();
        var asset = await SeedReadyImageAsync(organizationId: organizationId);
        _httpContextAccessor.HttpContext = new DefaultHttpContext();
        _httpContextAccessor.HttpContext!.Request.Headers["X-Organization-Id"] = Guid.NewGuid().ToString();

        await Assert.ThrowsAsync<ForbiddenException>(() => _service.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task LoggedInVisitor_CanReadPublishedCatalogImageWithoutHeader()
    {
        var asset = await SeedReadyImageAsync(organizationId: Guid.NewGuid());
        _publicCatalogEventReader.PublicEventIds.Add(_publicEventId);
        _httpContextAccessor.HttpContext = null;

        await using var stream = await _service.OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
