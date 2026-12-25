namespace Ticketing.Media.Application.Dtos;

public sealed record DirectUploadCommand
{
    public required string OwnerModule { get; init; }
    public Guid? OwnerEntityId { get; init; }
    /// <summary>Sự kiện đang sửa khi ảnh gắn với địa điểm (ảnh nền sơ đồ suất diễn).</summary>
    public Guid? ContextEventId { get; init; }
    public Guid? OrganizationId { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
    public required Stream Content { get; init; }
}

public sealed record UploadIntentCommand
{
    public required string OwnerModule { get; init; }
    public Guid? OwnerEntityId { get; init; }
    public Guid? OrganizationId { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
}

public sealed record UploadIntentResult
{
    public required Guid MediaId { get; init; }
    public required string UploadUrl { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
}

public sealed record InitChunkedUploadCommand
{
    public required string OwnerModule { get; init; }
    public Guid? OwnerEntityId { get; init; }
    public Guid? OrganizationId { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
}
