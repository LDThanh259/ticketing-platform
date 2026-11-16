using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Domain.Entities;

/// <summary>
/// Metadata một tài sản media. Binary sống trong storage (khóa <see cref="StorageKey"/>),
/// DB chỉ chứa metadata + storage key.
/// <para>
/// Liên kết lỏng tới module ngoài thông qua <see cref="OwnerModule"/> /
/// <see cref="OwnerEntityId"/> (không FK xuyên module).
/// </para>
/// </summary>
public class MediaAsset
{
    public const string PublicMapImageVisibility = "PublicMapVersion";

    public Guid Id { get; private set; }
    public string OwnerModule { get; private set; } = null!;
    public Guid? OwnerEntityId { get; private set; }
    public string FileName { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string? Checksum { get; private set; }
    public string? FailureReason { get; private set; }
    public MediaKind Kind { get; private set; }
    public string StorageProvider { get; private set; } = null!;
    public string StorageKey { get; private set; } = null!;
    public MediaStatus Status { get; private set; }
    public string? Visibility { get; private set; } = "Private";
    /// <summary>Marker that this asset was explicitly published as a map image.</summary>
    public Guid? PublicMapVersionId { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public Guid? CreatedOrganizationId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    public List<MediaVariant> Variants { get; private set; } = new();

    private MediaAsset() { }

    public static MediaAsset New(
        string ownerModule,
        Guid? ownerEntityId,
        string fileName,
        string contentType,
        long sizeBytes,
        MediaKind kind,
        string storageProvider,
        string storageKey,
        Guid? createdBy = null,
        Guid? createdOrganizationId = null)
    {
        var now = DateTime.UtcNow;
        return new MediaAsset
        {
            Id = Guid.NewGuid(),
            OwnerModule = ownerModule,
            OwnerEntityId = ownerEntityId,
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Kind = kind,
            StorageProvider = storageProvider,
            StorageKey = storageKey,
            Status = MediaStatus.Pending,
            // Catalog assets are eligible for their existing event-scoped public
            // read path. Other owner modules must explicitly publish an asset.
            Visibility = string.Equals(ownerModule, "Catalog", StringComparison.OrdinalIgnoreCase)
                ? "Public"
                : "Private",
            CreatedBy = createdBy,
            CreatedOrganizationId = createdOrganizationId,
            CreatedAt = now
        };
    }

    public void MarkUploaded(string? checksum)
    {
        Checksum = checksum;
        FailureReason = null;
        Status = MediaStatus.Processing;
    }

    /// <summary>
    /// Gán liên kết ngược tới entity của module khác (vd Catalog: Event.Id).
    /// Dùng cho orphan cleanup sau này — không phải FK xuyên module.
    /// </summary>
    public void AttachOwner(string ownerModule, Guid ownerEntityId)
    {
        if (!string.Equals(OwnerModule, ownerModule, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Media asset module does not match the requested owner module.");
        if (OwnerEntityId.HasValue && OwnerEntityId.Value != ownerEntityId)
            throw new InvalidOperationException("Media asset is already attached to another owner.");
        OwnerEntityId = ownerEntityId;
    }

    public void MarkReady()
    {
        FailureReason = null;
        Status = MediaStatus.Ready;
    }

    /// <summary>Explicitly marks a ready map asset public after its immutable version reference is established.</summary>
    public void MarkPublicMapImage(Guid mapVersionId)
    {
        if (Status != MediaStatus.Ready)
            throw new InvalidOperationException("Only ready media assets can be published.");
        if (!string.Equals(OwnerModule, "MapDefinition", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only MapDefinition assets can be published as map images.");
        if (mapVersionId == Guid.Empty)
            throw new ArgumentException("Map version id is required.", nameof(mapVersionId));
        Visibility = PublicMapImageVisibility;
        PublicMapVersionId = mapVersionId;
    }

    public void MarkFailed(string? reason = null)
    {
        Status = MediaStatus.Failed;
        FailureReason = string.IsNullOrWhiteSpace(reason)
            ? null
            : reason.Length <= 1000 ? reason : reason[..1000];
    }

    public void MarkDeleted()
    {
        Status = MediaStatus.Deleted;
        DeletedAt = DateTime.UtcNow;
    }
}

/// <summary>
/// Một biến thể được sinh ra sau khi xử lý asset (thumbnail, transcode...).
/// </summary>
public class MediaVariant
{
    public Guid Id { get; private set; }
    public Guid MediaAssetId { get; private set; }
    public MediaVariantType VariantType { get; private set; }
    public string StorageKey { get; private set; } = null!;
    public int? Width { get; private set; }
    public int? Height { get; private set; }
    public long SizeBytes { get; private set; }

    private MediaVariant() { }

    public static MediaVariant New(
        Guid mediaAssetId,
        MediaVariantType variantType,
        string storageKey,
        int? width,
        int? height,
        long sizeBytes)
    {
        return new MediaVariant
        {
            Id = Guid.NewGuid(),
            MediaAssetId = mediaAssetId,
            VariantType = variantType,
            StorageKey = storageKey,
            Width = width,
            Height = height,
            SizeBytes = sizeBytes
        };
    }
}
