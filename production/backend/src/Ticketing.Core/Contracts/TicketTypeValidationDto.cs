namespace Ticketing.Core.Contracts;

/// <summary>
/// TicketType snapshot từ Catalog — chỉ chứa field cần cho Booking validate.
/// MinPerOrder/MaxPerOrder nullable nếu không được cấu hình (fallback về 1/999999).
/// </summary>
public sealed record TicketTypeValidationDto(
    Guid TicketTypeId,
    Guid ShowId,
    string Name,
    decimal Price,
    int? MinPerOrder,
    int? MaxPerOrder,
    bool IsActive,
    DateTime? SalesStartAt,
    DateTime? SalesEndAt);