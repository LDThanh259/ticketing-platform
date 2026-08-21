namespace Ticketing.Catalog.Domain.Events;

/// <summary>
/// Published khi Event được publish (Draft → PendingReview → Published).
/// Là integration event gộp toàn bộ TicketType con.
/// </summary>
public sealed record EventPublishedDomainEvent(
    Guid EventId,
    Guid OrganizerId,
    IReadOnlyList<TicketTypeInfo> TicketTypes,
    DateTimeOffset OccurredAt);

/// <summary>
/// Published khi Event bị cancel.
/// </summary>
public sealed record EventCancelledDomainEvent(
    Guid EventId,
    string Reason,
    DateTimeOffset OccurredAt);

/// <summary>
/// Published khi Show bị cancel.
/// </summary>
public sealed record ShowCancelledDomainEvent(
    Guid ShowId,
    Guid EventId,
    DateTimeOffset OccurredAt);

/// <summary>
/// Published khi TicketType bị đóng bán sớm.
/// </summary>
public sealed record TicketTypeClosedDomainEvent(
    Guid TicketTypeId,
    Guid ShowId,
    DateTimeOffset OccurredAt);

/// <summary>
/// Thông tin tóm tắt TicketType cho integration event.
/// </summary>
public sealed record TicketTypeInfo(
    Guid TicketTypeId,
    Guid ShowId,
    string Name,
    decimal Price,
    int Capacity,
    Guid? SeatMapSectionId);