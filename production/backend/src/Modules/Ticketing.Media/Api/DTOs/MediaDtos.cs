using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Api.DTOs;

public sealed record DirectUploadRequest
{
    public required string OwnerModule { get; init; }
    public Guid? OwnerEntityId { get; init; }
    /// <summary>Sự kiện đang sửa sơ đồ, khi OwnerModule = MapDefinition (OwnerEntityId là địa điểm).</summary>
    public Guid? ContextEventId { get; init; }
    public required IFormFile File { get; init; }
}

public sealed record UploadIntentRequest
{
    public required string OwnerModule { get; init; }
    public Guid? OwnerEntityId { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
}

public sealed record InitChunkedUploadRequest
{
    public required string OwnerModule { get; init; }
    public Guid? OwnerEntityId { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
}

public sealed record MediaAssetResponse
{
    public Guid Id { get; init; }
    public string OwnerModule { get; init; } = null!;
    public Guid? OwnerEntityId { get; init; }
    public string FileName { get; init; } = null!;
    public string ContentType { get; init; } = null!;
    public long SizeBytes { get; init; }
    public MediaKind Kind { get; init; }
    public MediaStatus Status { get; init; }
    public string? FailureReason { get; init; }
    public string StorageProvider { get; init; } = null!;
    public DateTime CreatedAt { get; init; }
    public List<MediaVariantResponse> Variants { get; init; } = new();

    public static MediaAssetResponse From(MediaAsset asset) => new()
    {
        Id = asset.Id,
        OwnerModule = asset.OwnerModule,
        OwnerEntityId = asset.OwnerEntityId,
        FileName = asset.FileName,
        ContentType = asset.ContentType,
        SizeBytes = asset.SizeBytes,
        Kind = asset.Kind,
        Status = asset.Status,
        FailureReason = asset.FailureReason,
        StorageProvider = asset.StorageProvider,
        CreatedAt = asset.CreatedAt,
        Variants = asset.Variants.Select(MediaVariantResponse.From).ToList()
    };
}

public sealed record MediaVariantResponse
{
    public MediaVariantType VariantType { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public long SizeBytes { get; init; }

    public static MediaVariantResponse From(MediaVariant variant) => new()
    {
        VariantType = variant.VariantType,
        Width = variant.Width,
        Height = variant.Height,
        SizeBytes = variant.SizeBytes
    };
}

public sealed record UploadIntentResponse
{
    public required Guid MediaId { get; init; }
    public required string UploadUrl { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public required UploadStrategy Strategy { get; init; }
}

public sealed record InitChunkedUploadResponse
{
    public required Guid SessionId { get; init; }
    public required Guid MediaId { get; init; }
    public required long ChunkSizeBytes { get; init; }
    public required int TotalParts { get; init; }
    public required DateTime ExpiresAt { get; init; }
}

public sealed record PartUploadResponse
{
    public required string UploadId { get; init; }
    public required int PartNumber { get; init; }
    public string? UploadUrl { get; init; }
}

public sealed record UploadedPartDto
{
    public required int PartNumber { get; init; }
    public required long SizeBytes { get; init; }
}

public sealed record CompleteUploadResponse
{
    public required Guid SessionId { get; init; }
    public required Guid MediaId { get; init; }
    public required MediaStatus Status { get; init; }
}
