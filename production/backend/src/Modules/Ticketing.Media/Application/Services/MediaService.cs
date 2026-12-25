using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Domain.Events;
using Ticketing.Media.Options;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Media.Infrastructure.RabbitMq;
using Ticketing.Media.Infrastructure.RabbitMq.Messages;

namespace Ticketing.Media.Application.Services;

/// <summary>
/// Orchestrates media upload operations.
/// </summary>
public sealed class MediaService : IMediaService
{
    private readonly IStorageProvider _storageProvider;
    private readonly ImageProcessingService _imageProcessingService;
    private readonly IMediaRepository _mediaRepository;
    private readonly IPublicCatalogEventReader _publicCatalogEventReader;
    private readonly IUploadSessionRepository _sessionRepository;
    private readonly ICurrentUserContext _currentUser;
    private readonly IOutboxRepository _outboxRepository;
    private readonly IRabbitMqMessagePublisher _rabbitMq;
    private readonly MediaModuleOptions _options;
    private readonly ILogger<MediaService> _logger;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly IMediaReferenceReader? _mediaReferenceReader;
    private readonly IOrgPermissionEvaluator _permissions;
    private readonly Ticketing.Core.Contracts.EventAccess.IEventAccessEvaluator? _eventAccess;
    private readonly IFeatureFlags? _features;

    public MediaService(
        IStorageProvider storageProvider,
        ImageProcessingService imageProcessingService,
        IMediaRepository mediaRepository,
        IPublicCatalogEventReader publicCatalogEventReader,
        IUploadSessionRepository sessionRepository,
        ICurrentUserContext currentUser,
        IOutboxRepository outboxRepository,
        IRabbitMqMessagePublisher rabbitMq,
        IOptions<MediaModuleOptions> options,
        ILogger<MediaService> logger,
        IOrgPermissionEvaluator permissions,
        IHttpContextAccessor? httpContextAccessor = null,
        IMediaReferenceReader? mediaReferenceReader = null,
        Ticketing.Core.Contracts.EventAccess.IEventAccessEvaluator? eventAccess = null,
        IFeatureFlags? features = null)
    {
        _eventAccess = eventAccess;
        _features = features;
        _storageProvider = storageProvider;
        _imageProcessingService = imageProcessingService;
        _mediaRepository = mediaRepository;
        _publicCatalogEventReader = publicCatalogEventReader;
        _sessionRepository = sessionRepository;
        _currentUser = currentUser;
        _outboxRepository = outboxRepository;
        _rabbitMq = rabbitMq;
        _options = options.Value;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
        _mediaReferenceReader = mediaReferenceReader;
        _permissions = permissions;
    }

    public async Task<MediaAsset> CreateDirectUploadAsync(DirectUploadCommand command, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var organizationId = RequireOrganization(command.OrganizationId);
        await EnsureUploadPermissionAsync(organizationId, ct, command.OwnerModule, command.OwnerEntityId, command.ContextEventId);
        ValidateAllowedContentType(command.ContentType);
        ValidateSize(command.SizeBytes);
        ValidateUploadMetadata(command.OwnerModule, command.FileName);

        var key = BuildStorageKey(command.OwnerModule, command.FileName, command.ContentType);
        var asset = MediaAsset.New(
            command.OwnerModule,
            command.OwnerEntityId,
            command.FileName,
            command.ContentType,
            command.SizeBytes,
            ToMediaKind(command.ContentType),
            _options.StorageProvider,
            key,
            _currentUser.UserId,
            organizationId);

        // Lưu binary vào storage provider.
        await _storageProvider.SaveAsync(key, command.Content, command.ContentType, ct);

        // Magic-byte sniffing: xác thực content-type thực tế.
        // Với ảnh, không nhận dạng được magic byte nghĩa là định dạng lạ (TIFF/GIF/...):
        // từ chối tại đây thay vì đẩy bytes đó vào decoder.
        // Với tài liệu/video thì chỉ reject khi sniff ra định dạng KHÁC loại khai báo
        // (ví dụ khai image/jpeg nhưng thực chất là PDF); sniff null được bỏ qua vì
        // chúng không đi vào decoder.
        var detected = SniffContentType(command.Content);
        if (asset.Kind == MediaKind.Image && command.Content.CanSeek && detected is null)
        {
            _logger.LogWarning(
                "Image media {MediaId} has unrecognized magic bytes; rejecting before decode.",
                asset.Id);
            await _storageProvider.DeleteAsync(key, ct);
            throw new ValidationException(
                message: "Uploaded file is not a supported image format.");
        }

        if (detected is not null && !string.Equals(detected, command.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Content-type mismatch for media {MediaId}: declared {Declared}, detected {Detected}. Rejecting.",
                asset.Id, command.ContentType, detected);
            await _storageProvider.DeleteAsync(key, ct);
            throw new ValidationException(
                message: $"Declared content type '{command.ContentType}' does not match actual content '{detected}'.");
        }

        if (asset.Kind == MediaKind.Image)
        {
            // SaveAsync đã đọc stream đến cuối; reset position trước khi generate thumbnail.
            if (command.Content.CanSeek)
            {
                command.Content.Position = 0;
            }

            await GenerateThumbnailOrRejectAsync(asset, command.Content, () => _storageProvider.DeleteAsync(key, ct), ct);
        }

        await FinalizeUploadAsync(asset, isNew: true, ct);
        return asset;
    }

    public async Task<UploadIntentResult> CreateUploadIntentAsync(UploadIntentCommand command, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var organizationId = RequireOrganization(command.OrganizationId);
        // Không nhận ngữ cảnh sự kiện ở đây: các bước sau (confirm, ghi part) kiểm lại quyền theo
        // ảnh, không còn sự kiện đi kèm. Ảnh nền sơ đồ suất diễn đi đường tải trực tiếp.
        await EnsureUploadPermissionAsync(organizationId, ct, command.OwnerModule, command.OwnerEntityId);
        ValidateAllowedContentType(command.ContentType);
        ValidateSize(command.SizeBytes);
        ValidateUploadMetadata(command.OwnerModule, command.FileName);

        var key = BuildStorageKey(command.OwnerModule, command.FileName, command.ContentType);
        var strategy = ResolveStrategy(command.SizeBytes);

        var uploadUrl = await _storageProvider.GetPresignedUploadUrlAsync(
            key, TimeSpan.FromMinutes(_options.MinIO.PresignedUrlExpiryMinutes), ct)
            ?? throw new InvalidOperationException("Storage upload URL is unavailable.");

        var asset = MediaAsset.New(
            command.OwnerModule,
            command.OwnerEntityId,
            command.FileName,
            command.ContentType,
            command.SizeBytes,
            ToMediaKind(command.ContentType),
            _options.StorageProvider,
            key,
            _currentUser.UserId,
            organizationId);
        await _mediaRepository.AddAsync(asset, ct);

        return new UploadIntentResult
        {
            MediaId = asset.Id,
            UploadUrl = uploadUrl,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(_options.MinIO.PresignedUrlExpiryMinutes)
        };
    }

    public async Task<MediaAsset> ConfirmPresignedUploadAsync(Guid mediaId, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var asset = await _mediaRepository.GetByIdAsync(mediaId, ct)
            ?? throw new NotFoundException(message: $"Media asset {mediaId} not found.");
        await EnsureUploadOwnerAsync(asset, ct);

        // Xác minh object đã tồn tại (size/checksum) + resize sync nếu ảnh.
        await using var stream = await _storageProvider.GetAsync(asset.StorageKey, ct);
        if (stream.CanSeek && stream.Length != asset.SizeBytes)
        {
            asset.MarkFailed("Uploaded object size does not match metadata.");
            await _mediaRepository.UpdateAsync(asset, ct);
            throw new ValidationException(message: "Uploaded object size does not match metadata.");
        }
        var detected = SniffContentType(stream);
        if (asset.Kind == MediaKind.Image && stream.CanSeek && detected is null)
        {
            asset.MarkFailed("Uploaded object has unrecognized magic bytes.");
            await _mediaRepository.UpdateAsync(asset, ct);
            throw new ValidationException(
                message: "Uploaded file is not a supported image format.");
        }

        if (detected is not null && !string.Equals(detected, asset.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            asset.MarkFailed("Uploaded object content type does not match metadata.");
            await _mediaRepository.UpdateAsync(asset, ct);
            throw new ValidationException(message: "Uploaded object content type does not match metadata.");
        }
        if (asset.Kind == MediaKind.Image)
        {
            await GenerateThumbnailOrRejectAsync(asset, stream, async () =>
            {
                asset.MarkFailed("Uploaded object could not be processed as an image.");
                await _mediaRepository.UpdateAsync(asset, ct);
            }, ct);
        }

        await FinalizeUploadAsync(asset, isNew: false, ct);
        return asset;
    }

    public Task<MediaAsset?> GetAssetAsync(Guid id, CancellationToken ct = default)
        => GetAssetForCurrentUserAsync(id, ct);

    private async Task<MediaAsset?> GetAssetForCurrentUserAsync(Guid id, CancellationToken ct)
    {
        EnsureAuthenticated();
        var asset = await _mediaRepository.GetByIdAsync(id, ct);
        if (asset is not null) await EnsureReadableAsync(asset, ct);
        return asset;
    }

    public async Task<Stream?> OpenAssetStreamAsync(Guid id, CancellationToken ct = default)
    {
        var asset = await _mediaRepository.GetByIdAsync(id, ct);
        if (asset is null || asset.Status == MediaStatus.Deleted)
        {
            return null;
        }
        // Public Catalog images are intentionally readable by guests and logged-in
        // visitors alike. Private assets must use the same tenant-scoped API path
        // as metadata (the frontend resolves those to a blob with the org header).
        if (await IsPublicCatalogImageAsync(asset, ct))
        {
            return await OpenStoredAssetAsync(asset, ct);
        }
        EnsureAuthenticated();
        await EnsureReadableAsync(asset, ct);

        return await OpenStoredAssetAsync(asset, ct);
    }

    public async Task<(Stream Stream, string ContentType)?> OpenPublicThumbnailStreamAsync(
        Guid id, CancellationToken ct = default)
    {
        var asset = await _mediaRepository.GetByIdAsync(id, ct);
        if (asset is null || !await IsPublicCatalogImageAsync(asset, ct))
            return null;

        var thumbnail = asset.Variants.FirstOrDefault(v => v.VariantType == MediaVariantType.Thumbnail_200);
        var storageKey = thumbnail?.StorageKey ?? asset.StorageKey;
        var stream = await OpenStoredObjectAsync(asset.Id, storageKey, ct);
        return stream is null
            ? null
            : (stream, thumbnail is null ? asset.ContentType : "image/png");
    }

    /// <summary>Chiều rộng được phép cho ảnh public đã thu nhỏ — danh sách đóng để khoá cache không phình.</summary>
    public static readonly IReadOnlyList<int> PublicImageWidths = [480, 960, 1600];

    /// <summary>
    /// Ảnh catalog public đã thu nhỏ về <paramref name="width"/> (WebP). Bản thu nhỏ sinh một lần
    /// rồi lưu cạnh object gốc với khoá cố định, các lần sau chỉ đọc lại. Cùng điều kiện public
    /// với <see cref="OpenAssetStreamAsync"/>; ảnh không decode được thì trả ảnh gốc.
    /// </summary>
    public async Task<(Stream Stream, string ContentType)?> OpenPublicResizedImageAsync(
        Guid id, int width, CancellationToken ct = default)
    {
        if (!PublicImageWidths.Contains(width)) return null;
        var asset = await _mediaRepository.GetByIdAsync(id, ct);
        if (asset is null || !await IsPublicCatalogImageAsync(asset, ct))
            return null;

        var variantKey = $"{asset.StorageKey}.w{width}.webp";
        try
        {
            return (await _storageProvider.GetAsync(variantKey, ct), "image/webp");
        }
        catch (Exception ex) when (ex is Minio.Exceptions.ObjectNotFoundException or FileNotFoundException)
        {
            // Chưa có bản thu nhỏ — sinh ở dưới.
        }

        await using var original = await OpenStoredAssetAsync(asset, ct);
        if (original is null) return null;
        var buffer = new MemoryStream();
        await original.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        try
        {
            var (bytes, _, _, contentType) = _imageProcessingService.ResizeToWidth(buffer, width, cancellationToken: ct);
            try
            {
                await using var upload = new MemoryStream(bytes, writable: false);
                await _storageProvider.SaveAsync(variantKey, upload, contentType, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Lưu bản thu nhỏ chỉ là tối ưu: lỗi storage không được làm hỏng lượt xem ảnh.
                _logger.LogWarning(ex, "Could not store resized media variant. AssetId={AssetId} Width={Width}", asset.Id, width);
            }
            await buffer.DisposeAsync();
            return (new MemoryStream(bytes, writable: false), contentType);
        }
        catch (ValidationException ex)
        {
            _logger.LogWarning(ex, "Could not resize public media. AssetId={AssetId}", asset.Id);
            buffer.Position = 0;
            return (buffer, asset.ContentType);
        }
    }

    private async Task<Stream?> OpenStoredAssetAsync(MediaAsset asset, CancellationToken ct)
        => await OpenStoredObjectAsync(asset.Id, asset.StorageKey, ct);

    private async Task<Stream?> OpenStoredObjectAsync(Guid assetId, string storageKey, CancellationToken ct)
    {
        try
        {
            return await _storageProvider.GetAsync(storageKey, ct);
        }
        // MinIO và Local storage báo thiếu object khác nhau; cả hai đều là 404, không phải 500.
        catch (Exception ex) when (ex is Minio.Exceptions.ObjectNotFoundException or FileNotFoundException)
        {
            _logger.LogWarning(ex, "Media object is missing from storage. AssetId={AssetId} StorageKey={StorageKey}", assetId, storageKey);
            return null;
        }
    }

    /// <summary>
    /// URL presigned (ngắn hạn) để browser tải thẳng ảnh catalog công khai từ object
    /// storage, thay vì bắt API proxy toàn bộ bytes. Trả <c>null</c> ⇒ caller stream như cũ.
    ///
    /// <para><b>Vì sao chỉ ảnh public.</b> URL trả ra không cần header hay cookie, nên nó
    /// phải đúng bằng điều kiện mà <see cref="OpenAssetStreamAsync"/> đã cho phép anonymous:
    /// asset Ready + Image + <see cref="IsPublicCatalogImageAsync"/>. Visibility và
    /// OwnerModule tự nó KHÔNG đủ — cùng asset đó nhưng Catalog không Publish, hoặc map
    /// image chưa gắn show public, vẫn phải đi qua owner/org check.</para>
    ///
    /// <para><b>Vì sao provider không phát URL thì trả null.</b> Local
    /// (<c>SupportsPresignedUrl = false</c>) sinh URL <c>/api/media/internal-download/...</c>
    /// có chữ ký mà endpoint đó còn đòi chủ sở hữu đã đăng nhập và đúng tổ chức: đẩy URL đó
    /// cho khách anonymous sẽ vừa hỏng vừa lộ storage path. Trả null giữ nguyên luồng stream.</para>
    ///
    /// <para>URL không lưu xuống DB — sinh mới theo lần đọc và hết hạn sau
    /// <c>Media:MinIO:PresignedUrlExpiryMinutes</c>.</para>
    /// </summary>
    public async Task<string?> GetPublicDownloadRedirectUrlAsync(Guid id, CancellationToken ct = default)
    {
        // Asset null hoặc đã xoá: IsPublicCatalogImageAsync yêu cầu Ready nên tự loại —
        // endpoint không được redirect cho object không còn tồn tại.
        var asset = await _mediaRepository.GetByIdAsync(id, ct);
        if (asset is null || !await IsPublicCatalogImageAsync(asset, ct))
            return null;

        if (!_storageProvider.SupportsPresignedUrl)
            return null;

        var url = await _storageProvider.GetPresignedDownloadUrlAsync(
            asset.StorageKey, TimeSpan.FromMinutes(_options.MinIO.PresignedUrlExpiryMinutes), ct);

        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    private async Task<bool> IsPublicCatalogImageAsync(MediaAsset asset, CancellationToken ct)
    {
        if (asset.Status != MediaStatus.Ready || asset.Kind != MediaKind.Image)
            return false;

        if (string.Equals(asset.OwnerModule, "Catalog", StringComparison.OrdinalIgnoreCase))
            return string.Equals(asset.Visibility, "Public", StringComparison.OrdinalIgnoreCase)
                && asset.OwnerEntityId is Guid eventId
                && await _publicCatalogEventReader.IsPublicAsync(eventId, ct);

        // Map images require an explicit publication marker and an exact
        // public-show reference for any assigned version. Venue-level visibility
        // alone is insufficient.
        return string.Equals(asset.OwnerModule, "MapDefinition", StringComparison.OrdinalIgnoreCase)
            && string.Equals(asset.Visibility, MediaAsset.PublicMapImageVisibility, StringComparison.OrdinalIgnoreCase)
            && asset.PublicMapVersionId is not null
            && asset.OwnerEntityId is Guid venueId
            && await _publicCatalogEventReader.IsPublicMapImageAsync(asset.Id, venueId, ct);
    }

    public async Task<MediaUploadSession> InitiateChunkedUploadAsync(InitChunkedUploadCommand command, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var organizationId = RequireOrganization(command.OrganizationId);
        await EnsureUploadPermissionAsync(organizationId, ct, command.OwnerModule, command.OwnerEntityId);
        ValidateAllowedContentType(command.ContentType);
        ValidateSize(command.SizeBytes);
        ValidateUploadMetadata(command.OwnerModule, command.FileName);
        if (command.SizeBytes <= _options.PresignedSingleMaxBytes)
        {
            throw new ValidationException(message: "Chunked upload requires size over the presigned threshold.");
        }

        var key = BuildStorageKey(command.OwnerModule, command.FileName, command.ContentType);
        var chunked = _storageProvider as IChunkedStorageProvider
            ?? throw new InvalidOperationException("Configured storage provider does not support chunked upload.");

        var storageUploadId = await chunked.InitiateMultipartUploadAsync(key, command.ContentType, ct);
        var totalParts = (int)Math.Ceiling((double)command.SizeBytes / _options.ChunkSizeBytes);
        var expiresAt = DateTime.UtcNow.AddHours(_options.SessionExpiryHours);

        var asset = MediaAsset.New(
            command.OwnerModule,
            command.OwnerEntityId,
            command.FileName,
            command.ContentType,
            command.SizeBytes,
            ToMediaKind(command.ContentType),
            _options.StorageProvider,
            key,
            _currentUser.UserId,
            organizationId);
        await _mediaRepository.AddAsync(asset, ct);

        var session = MediaUploadSession.New(asset.Id, storageUploadId, _options.ChunkSizeBytes, totalParts, expiresAt);
        await _sessionRepository.AddSessionAsync(session, ct);
        return session;
    }

    public async Task<PartUploadInfo> GetPartUploadUrlAsync(Guid sessionId, int partNumber, CancellationToken ct = default)
    {
        var session = await _sessionRepository.GetSessionByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(message: $"Upload session {sessionId} not found.");

        if (partNumber < 1 || partNumber > session.TotalParts)
        {
            throw new ValidationException(message: $"Part number must be within [1..{session.TotalParts}].");
        }

        var chunked = _storageProvider as IChunkedStorageProvider
            ?? throw new InvalidOperationException("Configured storage provider does not support chunked upload.");

        var asset = await _mediaRepository.GetByIdAsync(session.MediaAssetId, ct)
            ?? throw new NotFoundException(message: $"Media asset {session.MediaAssetId} not found.");
        await EnsureUploadOwnerAsync(asset, ct);

        return await chunked.GetPartUploadUrlAsync(asset.StorageKey, session.UploadId, partNumber, session.Id, ct);
    }

    public async Task<MediaUploadSession> GetUploadSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var session = await _sessionRepository.GetSessionByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(message: $"Upload session {sessionId} not found.");
        var asset = await _mediaRepository.GetByIdAsync(session.MediaAssetId, ct)
            ?? throw new NotFoundException(message: "Media asset not found.");
        await EnsureUploadOwnerAsync(asset, ct);
        return session;
    }

    public async Task<MediaUploadSession> CompleteChunkedUploadAsync(Guid sessionId, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var session = await _sessionRepository.GetSessionByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(message: $"Upload session {sessionId} not found.");

        switch (session.Status)
        {
            case UploadSessionStatus.Completed:
                return session;
            case UploadSessionStatus.Aborted:
            case UploadSessionStatus.Expired:
                throw new ConflictException(message: $"Upload session {sessionId} is already {session.Status}.");
        }

        var chunked = _storageProvider as IChunkedStorageProvider
            ?? throw new InvalidOperationException("Configured storage provider does not support chunked upload.");

        var asset = await _mediaRepository.GetByIdAsync(session.MediaAssetId, ct)
            ?? throw new NotFoundException(message: $"Media asset {session.MediaAssetId} not found.");
        await EnsureUploadOwnerAsync(asset, ct);

        // Nối các part đã upload → hoàn tất object trên storage.
        var parts = await _sessionRepository.GetPartsAsync(session.Id, ct);
        if (parts.Count != session.TotalParts || parts.Select(p => p.PartNumber).Distinct().Count() != session.TotalParts ||
            parts.Select(p => p.PartNumber).OrderBy(n => n).SequenceEqual(Enumerable.Range(1, session.TotalParts)) == false ||
            parts.Any(p => p.SizeBytes <= 0) ||
            parts.Take(session.TotalParts - 1).Any(p => p.SizeBytes != session.ChunkSizeBytes) ||
            parts.Sum(p => p.SizeBytes) != asset.SizeBytes)
            throw new ValidationException(message: "All upload parts must be present and valid before completion.");

        var etags = parts.OrderBy(p => p.PartNumber)
            .Select(p => new PartETag { PartNumber = p.PartNumber, ETag = p.ETag ?? string.Empty })
            .ToList();
        await chunked.CompleteMultipartUploadAsync(asset.StorageKey, session.UploadId, etags, ct);

        await FinalizeUploadAsync(asset, isNew: false, ct);
        session.MarkCompleted();
        await _sessionRepository.UpdateSessionAsync(session, ct);
        return session;
    }

    private async Task FinalizeUploadAsync(MediaAsset asset, bool isNew, CancellationToken ct)
    {
        if (asset.Kind != MediaKind.Video)
        {
            asset.MarkReady();
            if (isNew)
                await _mediaRepository.AddAsync(asset, ct);
            else
                await _mediaRepository.UpdateAsync(asset, ct);
            return;
        }

        // Persist Processing before publishing so a fast worker can always find the asset.
        asset.MarkUploaded(null);
        if (isNew)
            await _mediaRepository.AddAsync(asset, ct);
        else
            await _mediaRepository.UpdateAsync(asset, ct);

        try
        {
            var published = await _rabbitMq.PublishAsync(
                MediaQueues.VideoTranscode,
                new VideoTranscodeRequest(asset.Id, asset.StorageKey, asset.ContentType, asset.SizeBytes),
                CancellationToken.None);
            if (!published)
                throw new InvalidOperationException("RabbitMQ did not accept the transcode request.");
        }
        catch (Exception ex)
        {
            asset.MarkFailed($"Could not queue video transcoding: {ex.GetType().Name}: {ex.Message}");
            await _mediaRepository.UpdateAsync(asset, CancellationToken.None);
            _logger.LogError(ex, "Could not queue video {MediaId} for transcoding; marked it failed.", asset.Id);
        }
    }

    public async Task AbortChunkedUploadAsync(Guid sessionId, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var session = await _sessionRepository.GetSessionByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(message: $"Upload session {sessionId} not found.");

        if (session.Status is UploadSessionStatus.Completed or UploadSessionStatus.Aborted)
        {
            return;
        }

        if (_storageProvider is IChunkedStorageProvider chunked)
        {
            var asset = await _mediaRepository.GetByIdAsync(session.MediaAssetId, ct);
            if (asset is not null)
            {
                await EnsureUploadOwnerAsync(asset, ct);
                await chunked.AbortMultipartUploadAsync(asset.StorageKey, session.UploadId, ct);
            }
        }

        session.MarkAborted();
        await _sessionRepository.UpdateSessionAsync(session, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        EnsureAuthenticated();
        var asset = await _mediaRepository.GetByIdAsync(id, ct)
            ?? throw new NotFoundException(message: $"Media asset {id} not found.");
        await EnsureOwnerAsync(asset, ct);

        if (asset.Status == MediaStatus.Deleted)
        {
            return;
        }

        if (string.Equals(asset.OwnerModule, "MapDefinition", StringComparison.OrdinalIgnoreCase)
            && _mediaReferenceReader is null)
        {
            // Fail closed: a MapDefinition asset without the reference reader means
            // the deployment lost the guard, so deletion must not silently proceed.
            throw new ConflictException(
                BusinessErrorCodes.Conflict,
                "Không kiểm tra được tham chiếu map image; không thể xóa ảnh sơ đồ.");
        }

        // Owner module là metadata: một asset mà owner lưu sai/stale không được lách qua
        // guard chỉ vì cột đó không phải "MapDefinition". Quét mọi snapshot.
        if (_mediaReferenceReader is not null
            && await _mediaReferenceReader.IsMapImageReferencedAsync(id, null, ct))
        {
            throw new ConflictException(
                BusinessErrorCodes.Conflict,
                "Ảnh vẫn được một map version tham chiếu; không thể xóa vật lý.");
        }

        asset.MarkDeleted();
        var storageKeys = new[] { asset.StorageKey }
            .Concat(asset.Variants.Select(variant => variant.StorageKey))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // Soft delete; vật lý dọn sau. Nếu có cross-module reference,
        // event bắt buộc không mất → Outbox.
        await _mediaRepository.CommitWithOutboxAsync(
            (connection, transaction) => connection is null
                ? _outboxRepository.WriteAsync(
                    "media",
                    asset.Id.ToString(),
                    "media.deleted",
                    new MediaDeletedEvent(asset.Id, asset.OwnerModule, asset.OwnerEntityId,
                        asset.StorageKey, DateTimeOffset.UtcNow, storageKeys),
                    ct)
                : _outboxRepository.WriteAsync(
                    "media",
                    asset.Id.ToString(),
                    "media.deleted",
                    new MediaDeletedEvent(asset.Id, asset.OwnerModule, asset.OwnerEntityId,
                        asset.StorageKey, DateTimeOffset.UtcNow, storageKeys),
                    connection,
                    transaction,
                    ct),
            ct);
    }

    private UploadStrategy ResolveStrategy(long sizeBytes)
        => sizeBytes <= _options.DirectUploadMaxBytes
            ? UploadStrategy.Direct
            : sizeBytes <= _options.PresignedSingleMaxBytes
                ? UploadStrategy.PresignedSingle
                : UploadStrategy.Chunked;

    private void ValidateAllowedContentType(string contentType)
    {
        var allowed =
            _options.AllowedImageContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase) ||
            _options.AllowedDocumentContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase) ||
            _options.AllowedVideoContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase);
        if (!allowed)
        {
            throw new ValidationException(message: $"Content type '{contentType}' is not allowed.");
        }
    }

    private void EnsureAuthenticated()
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null)
            throw new UnauthorizedException();
    }

    /// <summary>
    /// Chặn đường GHI khi user không có quyền tải lên trong đúng tổ chức đó.
    ///
    /// <para><b>Vì sao cần.</b> <c>X-Organization-Id</c> là giá trị client gửi lên, và
    /// <see cref="RequireOrganization"/> chỉ chặn <c>Guid.Empty</c> — nên trước đây user
    /// đăng nhập gõ tổ chức bất kỳ vẫn tạo được asset trong đó (rò dữ liệu; đường đọc thì
    /// <see cref="EnsureOwnerAsync"/> chặn nên không phải leo thang đặc quyền).
    /// <c>RequireOrganization</c> chỉ chứng minh "có ghi tên tổ chức nào đó", không chứng
    /// minh "được ở trong tổ chức đó".</para>
    ///
    /// <para><b>Vì sao hỏi Identity.</b> <c>IOrgPermissionEvaluator</c> tự kiểm tra actor có
    /// phải thành viên active của tổ chức không và lọc quyền theo scope org — một lần gọi
    /// chặn được cả hai. Không dùng <c>ICurrentUserContext.HasPermission</c>: nó đọc claim
    /// <c>permissions</c> mà token hệ thống không phát hành, nên luôn false.</para>
    ///
    /// <para>Thiếu user, thiếu dữ liệu tổ chức, hoặc không đủ quyền → cùng một 403,
    /// không lộ ra sự khác biệt cho người gọi dò.</para>
    /// </summary>
    private async Task EnsureUploadPermissionAsync(
        Guid organizationId, CancellationToken ct, string? ownerModule = null, Guid? ownerEntityId = null,
        Guid? contextEventId = null)
    {
        if (_currentUser.UserId is not Guid actor || organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        if (await _permissions.HasPermissionAsync(actor, MediaPermissions.UploadOrg, organizationId, ct))
            return;
        if (await CanUploadForEventAsync(actor, organizationId, ownerModule, ownerEntityId, ct))
            return;
        if (await CanUploadMapBackgroundAsync(actor, organizationId, ownerModule, ownerEntityId, contextEventId, ct))
            return;
        throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Không có quyền tải lên trong tổ chức này.");
    }

    /// <summary>
    /// Nhân sự sự kiện không có quyền tải lên cấp tổ chức: chỉ cho tải ảnh gắn với đúng sự kiện
    /// họ có <c>event.media.upload</c>, sự kiện thuộc tổ chức đang gửi. Flag tắt thì không áp dụng.
    /// </summary>
    private async Task<bool> CanUploadForEventAsync(
        Guid actor, Guid organizationId, string? ownerModule, Guid? ownerEntityId, CancellationToken ct)
    {
        if (_eventAccess is null || _features?.IsEnabled(FeatureNames.EventMembershipV1) != true) return false;
        if (ownerEntityId is not Guid eventId || !string.Equals(ownerModule, "Catalog", StringComparison.OrdinalIgnoreCase))
            return false;
        var access = await _eventAccess.GetAccessAsync(actor, eventId, ct);
        return access is not null
            && access.OrganizationId == organizationId
            && access.Has(Ticketing.Core.Contracts.EventAccess.EventPermissions.MediaUpload);
    }

    /// <summary>
    /// Ảnh nền sơ đồ suất diễn: tải dưới MapDefinition gắn với địa điểm (để gắn được vào sơ đồ),
    /// kèm sự kiện đang sửa. Cho phép khi người dùng có <c>event.maps.edit</c> và
    /// <c>event.media.upload</c> trên sự kiện đó trong tổ chức đang gửi, và địa điểm là địa điểm
    /// của sự kiện. Flag tắt thì không áp dụng.
    /// </summary>
    private async Task<bool> CanUploadMapBackgroundAsync(
        Guid actor, Guid organizationId, string? ownerModule, Guid? venueId, Guid? contextEventId, CancellationToken ct)
    {
        if (_eventAccess is null || _features?.IsEnabled(FeatureNames.EventMembershipV1) != true) return false;
        if (contextEventId is not Guid eventId || venueId is not Guid venue
            || !string.Equals(ownerModule, "MapDefinition", StringComparison.OrdinalIgnoreCase))
            return false;
        var access = await _eventAccess.GetAccessAsync(actor, eventId, ct);
        return access is not null
            && access.OrganizationId == organizationId
            && access.Has(Ticketing.Core.Contracts.EventAccess.EventPermissions.MapsEdit)
            && access.Has(Ticketing.Core.Contracts.EventAccess.EventPermissions.MediaUpload)
            && await _eventAccess.GetVenueIdAsync(eventId, ct) == venue;
    }

    /// <summary>
    /// Các bước ghi tiếp theo của luồng upload (confirm / ghi part / hoàn tất / huỷ session).
    /// <see cref="EnsureOwnerAsync"/> một mình KHÔNG đủ: nó kiểm tra chủ sở hữu và khớp
    /// tổ chức, nhưng không tự xác minh membership/quyền còn hiệu lực — ai đó bị rút
    /// khỏi tổ chức giữa chừng vẫn đọc header của lần trước là xong. Ghép cả hai để việc
    /// thu hồi quyền có hiệu lực ngay, đúng SLA của <c>checkin.execute</c> ở Admission.
    /// </summary>
    public async Task<bool> CanWriteUploadAsync(MediaAsset asset, CancellationToken ct = default)
    {
        try
        {
            await EnsureUploadPermissionAsync(asset.CreatedOrganizationId ?? Guid.Empty, ct, asset.OwnerModule, asset.OwnerEntityId);
            return true;
        }
        catch (ForbiddenException)
        {
            return false;
        }
    }

    private async Task EnsureUploadOwnerAsync(MediaAsset asset, CancellationToken ct)
    {
        await EnsureOwnerAsync(asset, ct);
        await EnsureUploadPermissionAsync(asset.CreatedOrganizationId ?? Guid.Empty, ct, asset.OwnerModule, asset.OwnerEntityId);
    }

    /// <summary>
    /// Đọc (metadata, nội dung): như <see cref="EnsureOwnerAsync"/>, thêm nhánh nhân sự sự kiện.
    /// Ảnh đã gắn với một sự kiện (banner, logo của bản nháp) đọc được bởi người có
    /// <c>event.read</c> trên sự kiện đó trong tổ chức đang gửi, dù không phải người tải lên.
    /// Xóa và các bước ghi vẫn chỉ dành cho người tải lên.
    /// </summary>
    private async Task EnsureReadableAsync(MediaAsset asset, CancellationToken ct)
    {
        if (await CanReadThroughEventAsync(asset, ct)) return;
        await EnsureOwnerAsync(asset, ct);
    }

    private async Task<bool> CanReadThroughEventAsync(MediaAsset asset, CancellationToken ct)
    {
        if (_eventAccess is null || _features?.IsEnabled(FeatureNames.EventMembershipV1) != true) return false;
        if (_currentUser.UserId is not Guid actor) return false;
        var organizationId = ReadOrganizationId();
        if (organizationId is null) return false;
        // Ảnh tải lên từ tổ chức khác thì không đọc qua nhánh này. Ảnh cũ hoặc ảnh seed chưa ghi
        // tổ chức tải lên (null) dựa vào tổ chức của sự kiện được gắn, kiểm tra ở dưới.
        if (asset.CreatedOrganizationId is Guid createdOrganizationId && createdOrganizationId != organizationId) return false;

        // Ảnh nền sơ đồ (MapDefinition, gắn với địa điểm): người sửa sơ đồ của một sự kiện trong
        // tổ chức được sao chép sơ đồ từ địa điểm của tổ chức (event.maps.edit), nên phải đọc được
        // ảnh nền của sơ đồ nguồn dù chưa công khai. Chỉ ảnh do chính tổ chức này tải lên.
        if (string.Equals(asset.OwnerModule, "MapDefinition", StringComparison.OrdinalIgnoreCase))
            return asset.CreatedOrganizationId == organizationId && (await _eventAccess.AccessibleEventIdsAsync(
                actor, organizationId, Ticketing.Core.Contracts.EventAccess.EventPermissions.MapsEdit, ct)).Count > 0;

        if (asset.OwnerEntityId is not Guid eventId
            || !string.Equals(asset.OwnerModule, "Catalog", StringComparison.OrdinalIgnoreCase))
            return false;
        var access = await _eventAccess.GetAccessAsync(actor, eventId, ct);
        return access is not null
            && access.OrganizationId == organizationId
            && access.Has(Ticketing.Core.Contracts.EventAccess.EventPermissions.Read);
    }

    private async Task EnsureOwnerAsync(MediaAsset asset, CancellationToken ct)
    {
        // Quyền hỏi Identity theo (userId, orgId) — KHÔNG dùng ICurrentUserContext.HasPermission.
        // Bản cũ đọc claim "permissions" mà token không bao giờ phát hành nên luôn false: nhánh
        // admin toàn cục chưa từng chạy, và mọi người kể cả admin hợp lệ đều bị chặn ở dưới.
        if (_currentUser.UserId is Guid actor)
        {
            var organizationId = ReadOrganizationId();
            if (organizationId is { } org &&
                await _permissions.HasPermissionAsync(
                    actor, MediaPermissions.ReadGlobal, org, ct))
                return;
        }

        if (!asset.CreatedBy.HasValue || asset.CreatedBy != _currentUser.UserId ||
            !asset.CreatedOrganizationId.HasValue)
            throw new ForbiddenException(message: "Media asset is outside the current user scope.");
        var currentOrganizationId = ReadOrganizationId();
        if (currentOrganizationId != asset.CreatedOrganizationId.Value)
            throw new ForbiddenException(message: "Media asset is outside the current organization scope.");
    }

    private static Guid RequireOrganization(Guid? organizationId)
    {
        if (organizationId is not { } id || id == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        return id;
    }

    private Guid? ReadOrganizationId()
    {
        var value = _httpContextAccessor?.HttpContext?.Request.Headers["X-Organization-Id"].FirstOrDefault();
        return Guid.TryParse(value, out var organizationId) && organizationId != Guid.Empty
            ? organizationId
            : null;
    }

    private static void ValidateUploadMetadata(string ownerModule, string fileName)
    {
        if (string.IsNullOrWhiteSpace(ownerModule) || ownerModule.Length > 64 ||
            ownerModule.Any(char.IsControl) || ownerModule.Contains('/') || ownerModule.Contains('\\'))
            throw new ValidationException(message: "Owner module is invalid.");
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 512 ||
            Path.GetFileName(fileName) != fileName || fileName.Any(char.IsControl))
            throw new ValidationException(message: "File name is invalid.");
    }

    private void ValidateSize(long sizeBytes)
    {
        if (sizeBytes <= 0 || sizeBytes > _options.MaxFileSizeBytes)
        {
            throw new ValidationException(message: $"File size {sizeBytes} exceeds allowed maximum.");
        }
    }

    private static MediaKind ToMediaKind(string contentType)
    {
        if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return MediaKind.Image;
        if (contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)) return MediaKind.Video;
        return MediaKind.Document;
    }

    private static string BuildStorageKey(string ownerModule, string fileName, string contentType)
    {
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = GetDefaultExtension(contentType);
        }

        return $"{ownerModule.ToLowerInvariant()}/{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}{ext}";
    }

    private static string GetDefaultExtension(string contentType) => contentType switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        "application/pdf" => ".pdf",
        "video/mp4" => ".mp4",
        "video/quicktime" => ".mov",
        "video/webm" => ".webm",
        _ => ".bin"
    };

    private static string? SniffContentType(Stream stream)
    {
        if (!stream.CanSeek)
        {
            return null;
        }

        var original = stream.Position;
        try
        {
            stream.Position = 0;
            Span<byte> header = stackalloc byte[16];
            var read = stream.Read(header);
            return MagicByteSniffer.DetermineContentType(header[..read]);
        }
        finally
        {
            stream.Position = original;
        }
    }

    /// <summary>
    /// Sinh thumbnail cho ảnh. Mọi lỗi decode là lỗi DỮ LIỆU, không phải lỗi hệ thống:
    /// dọn object (hoặc đánh dấu asset failed) rồi trả 400 thay vì để exception của
    /// decoder nổi lên thành 500. Chi tiết lỗi chỉ ghi log, không trả về client.
    /// </summary>
    private async Task GenerateThumbnailOrRejectAsync(
        MediaAsset asset,
        Stream source,
        Func<Task> cleanupAsync,
        CancellationToken ct)
    {
        try
        {
            await GenerateThumbnailAsync(asset, source, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Thumbnail generation failed for media {MediaId}.", asset.Id);
            await cleanupAsync();
            throw new ValidationException(message: "Image could not be processed.");
        }
    }

    private async Task GenerateThumbnailAsync(MediaAsset asset, Stream source, CancellationToken ct)
    {
        var (bytes, width, height, thumbContentType) =
            await _imageProcessingService.GenerateThumbnailAsync(source, ct);
        var variantKey = $"{asset.StorageKey}.thumb-200.png";
        await using var ms = new MemoryStream(bytes);
        await _storageProvider.SaveAsync(variantKey, ms, thumbContentType, ct);
        asset.Variants.Add(MediaVariant.New(asset.Id, MediaVariantType.Thumbnail_200, variantKey, width, height, bytes.Length));
    }
}
