using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Api.DTOs;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Domain.Events;
using Ticketing.Media.Infrastructure.RabbitMq.Messages;
using Ticketing.Media.Infrastructure.Workers;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;
namespace Ticketing.Media.Tests.Services;

public class MediaServiceTests
{
    private readonly FakeStorageProvider _storage = new();
    private readonly FakeMediaRepository _mediaRepo = new();
    private readonly FakeUploadSessionRepository _sessionRepo = new();
    private readonly FakeCurrentUser _currentUser = new();
    private readonly FakeOutboxRepository _outbox = new();
    private readonly FakeRabbitMqPublisher _rabbit = new();
    private readonly FakePublicCatalogEventReader _publicCatalogEventReader = new();
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly FakeHttpContextAccessor _httpContextAccessor = new();
    private readonly MediaModuleOptions _options = new()
    {
        StorageProvider = "Local",
        AllowedImageContentTypes = ["image/jpeg", "image/png", "image/webp"],
        AllowedDocumentContentTypes = ["application/pdf"],
        AllowedVideoContentTypes = ["video/mp4", "video/quicktime", "video/webm"],
        DirectUploadMaxMb = 10,
        PresignedSingleMaxMb = 100,
        ChunkedUploadMinMb = 100,
        ChunkSizeMb = 8,
        SessionExpiryHours = 24
    };

    private MediaService CreateService(
        IMediaReferenceReader? referenceReader = null,
        FakeOrgPermissionEvaluator? permissions = null,
        bool grantUpload = true)
    {
        _httpContextAccessor.HttpContext = new DefaultHttpContext();
        _httpContextAccessor.HttpContext.Request.Headers["X-Organization-Id"] = _organizationId.ToString();
        permissions ??= new FakeOrgPermissionEvaluator();
        // Mặc định cho happy path: mọi đường ghi giờ hỏi media.assets.upload.org.
        // Test tập trung vào việc TỪ CHỐI thì truyền grantUpload: false.
        if (grantUpload)
        {
            permissions.Granted.Add(MediaPermissions.UploadOrg);
        }

        return new MediaService(
            _storage,
            new ImageProcessingService(),
            _mediaRepo,
            _publicCatalogEventReader,
            _sessionRepo,
            _currentUser,
            _outbox,
            _rabbit,
            Microsoft.Extensions.Options.Options.Create(_options),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MediaService>.Instance,
            permissions,
            _httpContextAccessor,
            referenceReader);
    }
    [Fact]
    public async Task CreateDirectUpload_Image_SavesAndMarksReady()
    {
        var svc = CreateService();
        // Valid PNG header for thumbnail generation.
        var content = new MemoryStream(
            Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

        var asset = await svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            OwnerEntityId = Guid.NewGuid(),
            FileName = "photo.png",
            ContentType = "image/png",
            SizeBytes = content.Length,
            Content = content
        });

        Assert.NotNull(asset);
        Assert.Equal(MediaStatus.Ready, asset.Status);
        Assert.Equal(MediaKind.Image, asset.Kind);
        Assert.Equal(2, _storage.Objects.Count); // original + thumbnail
        Assert.True(_mediaRepo.Assets.ContainsKey(asset.Id));
        // Thumbnail variant được tạo cho ảnh.
        Assert.Contains(asset.Variants, v => v.VariantType == MediaVariantType.Thumbnail_200);
    }

    [Fact]
    public async Task CreateDirectUpload_ImageWithUnknownMagicBytes_Rejected()
    {
        var svc = CreateService();
        // GIF không có magic byte trong whitelist: trước đây file vẫn được lưu rồi mới đi
        // vào decoder, nay phải bị từ chối ngay tại đầu pipeline.
        var content = new MemoryStream(
            Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"));

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateDirectUploadAsync(new DirectUploadCommand
            {
                OwnerModule = "Catalog",
                OrganizationId = _organizationId,
                OwnerEntityId = Guid.NewGuid(),
                FileName = "avatar.png",
                ContentType = "image/png",
                SizeBytes = content.Length,
                Content = content
            }));

        Assert.Empty(_storage.Objects);
        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task CreateDirectUpload_Video_QueuesTranscodeAndStaysProcessing()
    {
        var svc = CreateService();
        var content = new MemoryStream(new byte[] { 0x01, 0x02, 0x03 });

        var asset = await svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            OwnerEntityId = Guid.NewGuid(),
            FileName = "movie.mp4",
            ContentType = "video/mp4",
            SizeBytes = content.Length,
            Content = content
        });

        Assert.Equal(MediaStatus.Processing, asset.Status);
        Assert.Same(asset, Assert.Single(_mediaRepo.Assets.Values));
        var published = Assert.Single(_rabbit.Published);
        Assert.Equal("media.video.transcode", published.Queue);
        Assert.Equal(asset.Id, Assert.IsType<VideoTranscodeRequest>(published.Message).MediaId);
    }

    [Fact]
    public async Task CreateDirectUpload_WithoutOrganizationFails()
    {
        var svc = CreateService();
        var content = new MemoryStream(new byte[] { 1 });

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            FileName = "orphan.png",
            ContentType = "image/png",
            SizeBytes = content.Length,
            Content = content
        }));
    }

    // =====================================================================
    // RÒ DỮ LIỆU QUA ĐƯỜNG GHI. Trước đây RequireOrganization chỉ chặn Guid.Empty,
    // nên user đã đăng nhập gõ X-Organization-Id của tổ chức bất kỳ vẫn tạo được
    // asset trong đó (đọc lại thì EnsureOwnerAsync chặn — nên đây là rò, không phải
    // leo thang đặc quyền). Các test dưới khoá lại đúng lỗ đó.
    // =====================================================================

    [Fact]
    public async Task CreateDirectUpload_WithoutUploadPermission_ThrowsAndWritesNothing()
    {
        var svc = CreateService(grantUpload: false);
        var content = new MemoryStream(new byte[] { 0x01 });

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = Guid.NewGuid(), // tổ chức của kẻ gọi, không phải tổ chức họ
            FileName = "intruder.png",
            ContentType = "image/png",
            SizeBytes = content.Length,
            Content = content
        }));

        // Chặn TRƯỚC mọi side effect: không có byte nào lên storage, không có row nào.
        Assert.Empty(_storage.Objects);
        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task CreateDirectUpload_UploadPermissionOfAnotherOrganization_Throws()
    {
        // Quyền tải lên có thật, nhưng của tổ chức khác → vẫn phải chặn.
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.GrantedPerOrg[MediaPermissions.UploadOrg] = new HashSet<Guid> { _organizationId };
        var svc = CreateService(permissions: permissions, grantUpload: false);
        var content = new MemoryStream(new byte[] { 0x01 });

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = Guid.NewGuid(),
            FileName = "intruder.png",
            ContentType = "image/png",
            SizeBytes = content.Length,
            Content = content
        }));

        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task CreateDirectUpload_AsksIdentityAboutTheTargetOrganization()
    {
        // Không được "có quyền ở tổ chức nào đó thì xong": Identity phải được hỏi đúng
        // tổ chức mà asset sắp ghi vào.
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.GrantedPerOrg[MediaPermissions.UploadOrg] = new HashSet<Guid> { _organizationId };
        var svc = CreateService(permissions: permissions, grantUpload: false);
        var foreignOrg = Guid.NewGuid();
        var content = new MemoryStream(new byte[] { 0x01 });

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = foreignOrg,
            FileName = "intruder.png",
            ContentType = "image/png",
            SizeBytes = content.Length,
            Content = content
        }));

        var asked = Assert.Single(permissions.Asked);
        Assert.Equal(_currentUser.UserId, asked.UserId);
        Assert.Equal(MediaPermissions.UploadOrg, asked.PermissionKey);
        Assert.Equal(foreignOrg, asked.OrganizationId);
    }

    [Fact]
    public async Task CreateUploadIntent_WithoutUploadPermission_IssuesNoUrlAndNoAsset()
    {
        var svc = CreateService(grantUpload: false);
        _storage.PresignedUploadUrl = "http://localhost/upload/abc";

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CreateUploadIntentAsync(new UploadIntentCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = Guid.NewGuid(),
            FileName = "doc.pdf",
            ContentType = "application/pdf",
            SizeBytes = 50 * 1024 * 1024
        }));

        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task InitiateChunkedUpload_WithoutUploadPermission_CreatesNoSession()
    {
        var svc = CreateService(grantUpload: false);

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.InitiateChunkedUploadAsync(new InitChunkedUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = Guid.NewGuid(),
            FileName = "movie.mp4",
            ContentType = "video/mp4",
            SizeBytes = 200 * 1024 * 1024
        }));

        Assert.Empty(_mediaRepo.Assets);
        Assert.Empty(_sessionRepo.Sessions);
    }

    [Fact]
    public async Task ConfirmPresignedUpload_AfterPermissionRevoked_Throws()
    {
        // Quyền thu hồi giữa chừng phải có hiệu lực ngay: EnsureOwnerAsync một mình
        // không hỏi membership nên nếu chỉ có nó thì lượt này vẫn lọt.
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.Granted.Add(MediaPermissions.UploadOrg);
        var svc = CreateService(permissions: permissions);

        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        var key = "catalog/2026/08/revoked.png";
        await _storage.SaveAsync(key, new MemoryStream(png), "image/png", CancellationToken.None);
        var asset = MediaAsset.New("Catalog", null, "photo.png", "image/png", png.Length, MediaKind.Image, "Local", key, _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        permissions.Granted.Remove(MediaPermissions.UploadOrg); // bị rút khỏi tổ chức

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.ConfirmPresignedUploadAsync(asset.Id));
        Assert.NotEqual(MediaStatus.Ready, asset.Status);
    }

    [Fact]
    public async Task CompleteChunkedUpload_AfterPermissionRevoked_Throws()
    {
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.Granted.Add(MediaPermissions.UploadOrg);
        var svc = CreateService(permissions: permissions);

        var asset = MediaAsset.New("Catalog", null, "big.pdf", "application/pdf", 152 * 1024 * 1024, MediaKind.Document, "Local", "cat/2026/08/big.pdf", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;
        var session = MediaUploadSession.New(asset.Id, "upload-revoked", _options.ChunkSizeBytes, 19, DateTime.UtcNow.AddHours(24));
        _sessionRepo.Sessions[session.Id] = session;
        for (var partNumber = 1; partNumber <= session.TotalParts; partNumber++)
            await _sessionRepo.AddPartAsync(MediaUploadPart.New(session.Id, partNumber, $"etag-{partNumber}", _options.ChunkSizeBytes));

        permissions.Granted.Remove(MediaPermissions.UploadOrg);

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CompleteChunkedUploadAsync(session.Id));
        Assert.Equal(UploadSessionStatus.InProgress, session.Status);
        Assert.Equal(MediaStatus.Pending, asset.Status);
    }

    [Fact]
    public async Task CreateDirectUpload_DisallowedContentType_Throws()
    {
        var svc = CreateService();
        var content = new MemoryStream(new byte[] { 0x01 });

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateDirectUploadAsync(new DirectUploadCommand
            {
                OwnerModule = "Catalog",
                OrganizationId = _organizationId,
                FileName = "evil.exe",
                ContentType = "application/x-msdownload",
                SizeBytes = 1,
                Content = content
            }));
        Assert.Empty(_storage.Objects);
        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task CreateDirectUpload_TooLarge_Throws()
    {
        var svc = CreateService();
        var content = new MemoryStream(new byte[] { 0x01 });

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.CreateDirectUploadAsync(new DirectUploadCommand
            {
                OwnerModule = "Catalog",
                OrganizationId = _organizationId,
                FileName = "big.pdf",
                ContentType = "application/pdf",
                SizeBytes = _options.MaxFileSizeBytes + 1,
                Content = content
            }));
        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task CreateUploadIntent_ReturnsUploadUrlAndMediaId()
    {
        var svc = CreateService();
        _storage.PresignedUploadUrl = "http://localhost/upload/abc";

        var result = await svc.CreateUploadIntentAsync(new UploadIntentCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            FileName = "doc.pdf",
            ContentType = "application/pdf",
            SizeBytes = 50 * 1024 * 1024 // 50MB → presigned
        });

        Assert.NotEqual(Guid.Empty, result.MediaId);
        Assert.Equal("http://localhost/upload/abc", result.UploadUrl);
        Assert.Single(_mediaRepo.Assets);
    }

    [Fact]
    public async Task CreateUploadIntent_RejectsPathLikeFileName()
    {
        var svc = CreateService();
        _storage.PresignedUploadUrl = "https://storage/upload";

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateUploadIntentAsync(new UploadIntentCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            FileName = "../escape.pdf",
            ContentType = "application/pdf",
            SizeBytes = 3
        }));

        Assert.Empty(_mediaRepo.Assets);
    }

    [Fact]
    public async Task ConfirmPresignedUpload_Image_MarksReadyAndAddsVariant()
    {
        var svc = CreateService();
        // Seed an asset with actual image bytes in storage.
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        var key = "catalog/2026/08/abc.png";
        await _storage.SaveAsync(key, new MemoryStream(png), "image/png", CancellationToken.None);

        var asset = MediaAsset.New("Catalog", null, "photo.png", "image/png", png.Length, MediaKind.Image, "Local", key, _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        var result = await svc.ConfirmPresignedUploadAsync(asset.Id);

        Assert.Equal(MediaStatus.Ready, result.Status);
        Assert.Contains(result.Variants, v => v.VariantType == MediaVariantType.Thumbnail_200);
    }

    [Fact]
    public async Task ConfirmPresignedUpload_Video_QueuesTranscodeAndStaysProcessing()
    {
        var svc = CreateService();
        var bytes = new byte[] { 0x01, 0x02, 0x03 };
        var key = "catalog/2026/08/movie.mp4";
        await _storage.SaveAsync(key, new MemoryStream(bytes), "video/mp4", CancellationToken.None);

        var asset = MediaAsset.New("Catalog", null, "movie.mp4", "video/mp4", bytes.Length, MediaKind.Video, "Local", key, _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        var result = await svc.ConfirmPresignedUploadAsync(asset.Id);

        Assert.Equal(MediaStatus.Processing, result.Status);
        Assert.Equal(1, _mediaRepo.UpdateCount);
        var published = Assert.Single(_rabbit.Published);
        Assert.Equal("media.video.transcode", published.Queue);
        Assert.Equal(asset.Id, Assert.IsType<VideoTranscodeRequest>(published.Message).MediaId);
    }

    [Fact]
    public async Task ConfirmPresignedUpload_MismatchedObjectMarksFailed()
    {
        var svc = CreateService();
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var key = "catalog/2026/08/mismatch.pdf";
        await _storage.SaveAsync(key, new MemoryStream(bytes), "application/pdf", CancellationToken.None);
        var asset = MediaAsset.New("Catalog", null, "document.pdf", "application/pdf", bytes.Length, MediaKind.Document, "Local", key, _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        await Assert.ThrowsAsync<ValidationException>(() => svc.ConfirmPresignedUploadAsync(asset.Id));
        Assert.Equal(MediaStatus.Failed, asset.Status);
    }

    [Fact]
    public async Task DeleteAsync_SoftDeletesAndWritesOutbox()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "a.pdf", "application/pdf", 100, MediaKind.Document, "Local", "cat/2026/08/a.pdf", _currentUser.UserId, _organizationId);
        const string variantKey = "cat/2026/08/a.pdf.thumb-200.png";
        asset.Variants.Add(MediaVariant.New(asset.Id, MediaVariantType.Thumbnail_200, variantKey, null, null, 1));
        _mediaRepo.Assets[asset.Id] = asset;

        await svc.DeleteAsync(asset.Id);

        Assert.Equal(MediaStatus.Deleted, asset.Status);
        Assert.NotNull(asset.DeletedAt);
        Assert.Equal(0, _mediaRepo.UpdateCount);
        Assert.Equal(1, _mediaRepo.CommitWithOutboxCount);
        var evt = Assert.Single(_outbox.Written);
        Assert.Equal("media.deleted", evt.EventType);
        Assert.Equal(asset.Id.ToString(), evt.AggregateId);
        var deleted = Assert.IsType<MediaDeletedEvent>(evt.Payload);
        Assert.Contains(asset.StorageKey, deleted.StorageKeys!);
        Assert.Contains(variantKey, deleted.StorageKeys!);
    }

    [Fact]
    public async Task DeleteAsync_MapImage_FailsClosedWhenReferenceReaderIsMissing()
    {
        var svc = CreateService();
        var asset = MediaAsset.New(
            "MapDefinition", Guid.NewGuid(), "map.png", "image/png", 10, MediaKind.Image,
            "Local", "mapdef/2026/08/map.png", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        // A deployment that lost IMediaReferenceReader must not silently delete a
        // map image that a snapshot may still reference.
        await Assert.ThrowsAsync<ConflictException>(() => svc.DeleteAsync(asset.Id));
        Assert.NotEqual(MediaStatus.Deleted, asset.Status);
    }

    [Fact]
    public async Task DeleteAsync_MapImage_RejectedWhileSnapshotReferencesIt()
    {
        var reader = new FakeMediaReferenceReader();
        var svc = CreateService(reader);
        var venueId = Guid.NewGuid();
        var asset = MediaAsset.New(
            "MapDefinition", venueId, "map.png", "image/png", 10, MediaKind.Image,
            "Local", "mapdef/2026/08/map.png", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        await svc.DeleteAsync(asset.Id);
        Assert.Equal(MediaStatus.Deleted, asset.Status);

        var referenced = MediaAsset.New(
            "MapDefinition", venueId, "map-2.png", "image/png", 10, MediaKind.Image,
            "Local", "mapdef/2026/08/map-2.png", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[referenced.Id] = referenced;
        reader.ReferencedMediaIds.Add(referenced.Id);

        await Assert.ThrowsAsync<ConflictException>(() => svc.DeleteAsync(referenced.Id));
        Assert.NotEqual(MediaStatus.Deleted, referenced.Status);
    }

    [Fact]
    public async Task DeleteAsync_StaleOwnerModule_StillHonoursMapReference()
    {
        var reader = new FakeMediaReferenceReader();
        var svc = CreateService(reader);
        // Owner lưu sai: guard không được tin vào cột này để lách qua snapshot còn giữ ảnh.
        var asset = MediaAsset.New(
            "Catalog", null, "map.png", "image/png", 10, MediaKind.Image,
            "Local", "mapdef/2026/08/map.png", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;
        reader.ReferencedMediaIds.Add(asset.Id);

        await Assert.ThrowsAsync<ConflictException>(() => svc.DeleteAsync(asset.Id));
        Assert.NotEqual(MediaStatus.Deleted, asset.Status);
    }

    [Fact]
    public async Task GetAsset_OtherOwnerIsForbidden()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "a.pdf", "application/pdf", 1, MediaKind.Document, "Local", "cat/a.pdf", Guid.NewGuid());
        _mediaRepo.Assets[asset.Id] = asset;
        await Assert.ThrowsAsync<ForbiddenException>(() => svc.GetAssetAsync(asset.Id));
    }

    [Fact]
    public async Task OpenAssetStream_OtherOwnerIsForbidden()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "a.pdf", "application/pdf", 1, MediaKind.Document, "Local", "cat/other.pdf", Guid.NewGuid());
        _mediaRepo.Assets[asset.Id] = asset;
        _storage.Objects[asset.StorageKey] = [1];
        await Assert.ThrowsAsync<ForbiddenException>(() => svc.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task LegacyUnownedAsset_CannotBeRead()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "legacy.pdf", "application/pdf", 1, MediaKind.Document, "Local", "cat/legacy.pdf");
        _mediaRepo.Assets[asset.Id] = asset;
        _storage.Objects[asset.StorageKey] = [1];

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.OpenAssetStreamAsync(asset.Id));
    }

    // Trước đây nhánh "admin đọc được mọi asset" trong EnsureOwner được viết bằng
    // ICurrentUserContext.HasPermission — luôn false vì claim "permissions" không tồn tại,
    // nên nhánh đó chết và admin hợp lệ cũng bị chặn. Hai test dưới khẳng định nhánh chạy được
    // khi Identity thực sự cấp quyền, và vẫn chặn khi không có quyền đó.
    [Fact]
    public async Task GlobalMediaReader_CanReadAnAssetTheyDoNotOwn()
    {
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.Granted.Add(MediaPermissions.ReadGlobal);
        var svc = CreateService(permissions: permissions);

        var asset = MediaAsset.New("Catalog", null, "a.pdf", "application/pdf", 1, MediaKind.Document, "Local", "cat/admin.pdf", Guid.NewGuid());
        _mediaRepo.Assets[asset.Id] = asset;
        _storage.Objects[asset.StorageKey] = [1];

        var stream = await svc.OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task WithoutTheGlobalPermission_ReadingAnotherOwnersAssetIsStillForbidden()
    {
        var permissions = new FakeOrgPermissionEvaluator();   // không cấp gì
        var svc = CreateService(permissions: permissions);

        var asset = MediaAsset.New("Catalog", null, "a.pdf", "application/pdf", 1, MediaKind.Document, "Local", "cat/plain.pdf", Guid.NewGuid());
        _mediaRepo.Assets[asset.Id] = asset;
        _storage.Objects[asset.StorageKey] = [1];

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task Delete_OtherOwnerIsForbiddenAndDoesNotWriteOutbox()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "a.pdf", "application/pdf", 1, MediaKind.Document, "Local", "cat/delete.pdf", Guid.NewGuid());
        _mediaRepo.Assets[asset.Id] = asset;
        await Assert.ThrowsAsync<ForbiddenException>(() => svc.DeleteAsync(asset.Id));
        Assert.Equal(MediaStatus.Pending, asset.Status);
        Assert.Empty(_outbox.Written);
    }

    [Fact]
    public async Task InitiateChunkedUpload_SmallFile_Throws()
    {
        var svc = CreateService();

        await Assert.ThrowsAsync<ValidationException>(() =>
            svc.InitiateChunkedUploadAsync(new InitChunkedUploadCommand
            {
                OwnerModule = "Catalog",
            OrganizationId = _organizationId,
                FileName = "video.mp4",
                ContentType = "video/mp4",
                SizeBytes = 10 * 1024 * 1024 // 10MB → not chunked
            }));
    }

    [Fact]
    public async Task CompleteChunkedUpload_Video_PublishesTranscodeRequest()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "movie.mp4", "video/mp4", 200 * 1024 * 1024, MediaKind.Video, "Local", "cat/2026/08/movie.mp4", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        var session = MediaUploadSession.New(asset.Id, "upload-1", _options.ChunkSizeBytes, 25, DateTime.UtcNow.AddHours(24));
        _sessionRepo.Sessions[session.Id] = session;
        for (var partNumber = 1; partNumber <= session.TotalParts; partNumber++)
            await _sessionRepo.AddPartAsync(MediaUploadPart.New(session.Id, partNumber, $"etag-{partNumber}", _options.ChunkSizeBytes));

        var result = await svc.CompleteChunkedUploadAsync(session.Id);

        Assert.Equal(UploadSessionStatus.Completed, result.Status);
        Assert.Equal(MediaStatus.Processing, asset.Status); // video chờ transcode
        var published = Assert.Single(_rabbit.Published);
        Assert.Equal("media.video.transcode", published.Queue);
        var request = Assert.IsType<VideoTranscodeRequest>(published.Message);
        Assert.Equal(asset.Id, request.MediaId);
        Assert.Equal(asset.SizeBytes, request.SizeBytes);
        Assert.Equal(1, _mediaRepo.UpdateCount); // Processing persisted before the message is sent
    }

    [Fact]
    public async Task CreateDirectUpload_Video_WhenQueueRejectsRequest_MarksFailedWithReason()
    {
        _rabbit.PublishResult = false;
        var svc = CreateService();
        var content = new MemoryStream(new byte[] { 0x01, 0x02, 0x03 });

        var asset = await svc.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            FileName = "movie.mp4",
            ContentType = "video/mp4",
            SizeBytes = content.Length,
            Content = content
        });

        Assert.Equal(MediaStatus.Failed, asset.Status);
        Assert.Contains("Could not queue video transcoding", asset.FailureReason);
        Assert.Contains("RabbitMQ did not accept", asset.FailureReason);
        Assert.Same(asset, Assert.Single(_mediaRepo.Assets.Values));
    }

    [Fact]
    public async Task CompleteChunkedUpload_Document_MarksReady()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "big.pdf", "application/pdf", 152 * 1024 * 1024, MediaKind.Document, "Local", "cat/2026/08/big.pdf", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;

        var session = MediaUploadSession.New(asset.Id, "upload-2", _options.ChunkSizeBytes, 19, DateTime.UtcNow.AddHours(24));
        _sessionRepo.Sessions[session.Id] = session;
        for (var partNumber = 1; partNumber <= session.TotalParts; partNumber++)
            await _sessionRepo.AddPartAsync(MediaUploadPart.New(session.Id, partNumber, $"etag-{partNumber}", _options.ChunkSizeBytes));

        var result = await svc.CompleteChunkedUploadAsync(session.Id);

        Assert.Equal(UploadSessionStatus.Completed, result.Status);
        Assert.Equal(MediaStatus.Ready, asset.Status);
        Assert.Empty(_rabbit.Published);
    }

    [Fact]
    public async Task CompleteChunkedUpload_MissingPartIsRejected()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "big.pdf", "application/pdf", 16 * 1024 * 1024, MediaKind.Document, "Local", "cat/big.pdf", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;
        var session = MediaUploadSession.New(asset.Id, "upload-missing", _options.ChunkSizeBytes, 2, DateTime.UtcNow.AddHours(1));
        _sessionRepo.Sessions[session.Id] = session;
        await _sessionRepo.AddPartAsync(MediaUploadPart.New(session.Id, 1, "etag-1", _options.ChunkSizeBytes));

        await Assert.ThrowsAsync<ValidationException>(() => svc.CompleteChunkedUploadAsync(session.Id));
        Assert.Equal(UploadSessionStatus.InProgress, session.Status);
        Assert.Equal(MediaStatus.Pending, asset.Status);
    }

    [Fact]
    public async Task GetPartUploadUrl_UsesPublicSessionIdRoute()
    {
        var svc = CreateService();
        var asset = MediaAsset.New("Catalog", null, "big.pdf", "application/pdf", 16 * 1024 * 1024, MediaKind.Document, "Local", "cat/url.pdf", _currentUser.UserId, _organizationId);
        _mediaRepo.Assets[asset.Id] = asset;
        var session = MediaUploadSession.New(asset.Id, "upload-url", _options.ChunkSizeBytes, 2, DateTime.UtcNow.AddHours(1));
        _sessionRepo.Sessions[session.Id] = session;

        var result = await svc.GetPartUploadUrlAsync(session.Id, 1);

        Assert.Equal($"/api/media/large-upload/{session.Id}/parts/1", result.UploadUrl);
    }

    [Fact]
    public async Task TranscodeAsync_WhenFfmpegUnavailable_DoesNotMarkReady()
    {
        _options.Transcode.FfmpegPath = "ffmpeg-not-installed-for-test";
        var asset = MediaAsset.New("Catalog", null, "movie.mp4", "video/mp4", 10, MediaKind.Video, "Local", "cat/movie.mp4", _currentUser.UserId, _organizationId);
        asset.MarkUploaded(null);
        _mediaRepo.Assets[asset.Id] = asset;
        _storage.Objects[asset.StorageKey] = [0, 1, 2];
        var service = new MediaTranscodeService(
            _storage,
            _mediaRepo,
            _outbox,
            Microsoft.Extensions.Options.Options.Create(_options),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MediaTranscodeService>.Instance);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            service.TranscodeAsync(new VideoTranscodeRequest(asset.Id, asset.StorageKey, asset.ContentType, asset.SizeBytes)));

        Assert.Equal(MediaStatus.Processing, asset.Status);
        Assert.Empty(_outbox.Written);
    }

    [Fact]
    public async Task MarkFailedAsync_StoresReasonAndDoesNotOverwriteReadyAsset()
    {
        var asset = MediaAsset.New("Catalog", null, "movie.mp4", "video/mp4", 10, MediaKind.Video, "Local", "cat/movie.mp4", _currentUser.UserId, _organizationId);
        asset.MarkUploaded(null);
        _mediaRepo.Assets[asset.Id] = asset;
        var service = new MediaTranscodeService(
            _storage,
            _mediaRepo,
            _outbox,
            Microsoft.Extensions.Options.Options.Create(_options),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MediaTranscodeService>.Instance);

        await service.MarkFailedAsync(asset.Id, "transcode failed after retry limit");

        Assert.Equal(MediaStatus.Failed, asset.Status);
        Assert.Equal("transcode failed after retry limit", asset.FailureReason);
        Assert.Equal(asset.FailureReason, MediaAssetResponse.From(asset).FailureReason);

        asset.MarkReady();
        await service.MarkFailedAsync(asset.Id, "stale failure message");

        Assert.Equal(MediaStatus.Ready, asset.Status);
        Assert.Null(asset.FailureReason);
    }

    [Fact]
    public async Task VerifyFfmpegAvailableAsync_ThrowsWhenExecutableIsMissing()
    {
        var missingExecutable = Path.Combine(Path.GetTempPath(), $"ffmpeg-missing-{Guid.NewGuid():N}");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MediaTranscodeService.VerifyFfmpegAvailableAsync(missingExecutable));

        Assert.Contains("Required ffmpeg executable", exception.Message);
        Assert.Contains("unavailable", exception.Message);
    }
}
