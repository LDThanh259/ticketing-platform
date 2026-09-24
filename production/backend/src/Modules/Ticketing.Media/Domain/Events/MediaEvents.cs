using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Domain.Events;

/// <summary>
/// Event báo hiệu một media đã được upload thành công (storage sẵn sàng).
/// Dùng cho presigned/chunked khi cần side-effect bất đồng bộ (transcode).
/// </summary>
public sealed record MediaUploadedEvent(
    Guid MediaId,
    string OwnerModule,
    Guid? OwnerEntityId,
    string StorageKey,
    string ContentType,
    MediaKind Kind,
    long SizeBytes,
    DateTimeOffset OccurredAt);

/// <summary>
/// Event xoá media. Bắt buộc qua Outbox khi có module khác tham chiếu
/// để module đó gỡ reference mà không bị mất event.
/// </summary>
public sealed record MediaDeletedEvent(
    Guid MediaId,
    string OwnerModule,
    Guid? OwnerEntityId,
    string StorageKey,
    DateTimeOffset OccurredAt,
    IReadOnlyList<string>? StorageKeys = null);

/// <summary>
/// Event media đã được xử lý xong (thumbnail/transcode) — để các module khác
/// biết asset sẵn sàng sử dụng.
/// </summary>
public sealed record MediaReadyEvent(
    Guid MediaId,
    string StorageKey,
    string ContentType,
    MediaKind Kind,
    DateTimeOffset OccurredAt);
