using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Core.Exceptions;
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
    private readonly MediaService _service;

    public PublicMediaReadTests()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions { StorageProvider = "Local" });
        _service = new MediaService(
            _storage, new ImageProcessingService(), _repository, _publicCatalogEventReader,
            new FakeUploadSessionRepository(),
            _user, new FakeOutboxRepository(), new FakeRabbitMqPublisher(), options, NullLogger<MediaService>.Instance);
    }

    private async Task<MediaAsset> SeedReadyImageAsync(bool authenticated = true)
    {
        _user.IsAuthenticated = authenticated;
        _user.UserId = authenticated ? Guid.NewGuid() : null;
        await using var png = new MemoryStream(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        var asset = await _service.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OwnerEntityId = _publicEventId,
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
}
