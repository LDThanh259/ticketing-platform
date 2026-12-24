namespace Ticketing.Catalog.Application.Commands;

/// <param name="ExpectedUpdatedAt">Phiên bản client đã xem trước khi hủy (UpdatedAt); khác = 409.</param>
/// <param name="NotifyBuyers">false = không gửi thư báo hủy; hoàn tiền không đổi.</param>
public sealed record CancelEventCommand(
    Guid EventId, Guid OrganizerId, string Reason, Guid OrganizationId = default,
    DateTime? ExpectedUpdatedAt = null, bool NotifyBuyers = true);
