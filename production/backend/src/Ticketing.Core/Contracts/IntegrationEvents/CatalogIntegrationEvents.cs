namespace Ticketing.Core.Contracts.IntegrationEvents;

/// <summary>
/// Integration event khi Event được publish — gộp toàn bộ TicketType con.
/// Các module khác (Inventory, Notification) consume để khởi tạo tồn kho / thông báo.
/// Đặt ở Core để cả Catalog (publisher) và Inventory (consumer) reference được
/// mà không phải reference chéo module (phase0 decision: event contracts trong Core).
/// <para>
/// Compatibility contract: a legacy ticket type may omit MapVersionId only when
/// SeatMapSectionId is null (GA/online). A section-backed legacy payload is
/// terminal/quarantined until an authoritative immutable snapshot is backfilled
/// or the event is republished.
/// </para>
/// </summary>
public sealed record EventPublishedIntegrationEvent(
    Guid EventId,
    Guid OrganizerId,
    string Title,
    DateTime StartAt,
    DateTime EndAt,
    string Status,
    IReadOnlyList<TicketTypePayload> TicketTypes,
    DateTimeOffset OccurredAt);

/// <summary>
/// Integration event khi manual review reject Event.
/// </summary>
public sealed record EventRejectedIntegrationEvent(
    Guid EventId,
    Guid OrganizerId,
    Guid ReviewerId,
    string Reason,
    DateTimeOffset OccurredAt);

/// <summary>
/// Integration event khi Event bị cancel — Booking/Inventory/Notification phản ứng.
/// </summary>
public sealed record EventCancelledIntegrationEvent(
    Guid EventId,
    string Reason,
    DateTimeOffset OccurredAt,
    // Mặc định true để message cũ trong outbox (không có trường này) vẫn gửi thư như trước.
    // false chỉ bỏ thư báo hủy; hoàn tiền vẫn chạy.
    bool NotifyBuyers = true);

/// <summary>
/// Integration event khi Show bị cancel.
/// </summary>
public sealed record ShowCancelledIntegrationEvent(
    Guid ShowId,
    Guid EventId,
    DateTimeOffset OccurredAt);

/// <summary>
/// Integration event khi TicketType bị đóng bán sớm — Inventory dừng nhận giữ chỗ mới.
/// </summary>
public sealed record TicketTypeClosedIntegrationEvent(
    Guid TicketTypeId,
    Guid ShowId,
    DateTimeOffset OccurredAt);

/// <summary>
/// Payload tóm tắt TicketType cho integration event.
/// </summary>
public sealed record TicketTypePayload(
    Guid TicketTypeId,
    Guid ShowId,
    string Name,
    decimal Price,
    int Capacity,
    int MinPerOrder,
    int MaxPerOrder,
    Guid? SeatMapSectionId,
    /// <summary>
    /// Immutable map version for a section-backed ticket type. Legacy payloads
    /// may omit it only when SeatMapSectionId is null; reserved legacy payloads
    /// are quarantined and must be backfilled or republished before replay.
    /// </summary>
    Guid? MapVersionId,
    DateTime SaleStartAt,
    DateTime SaleEndAt,
    IReadOnlyList<Guid>? SeatDefinitionIds = null);
