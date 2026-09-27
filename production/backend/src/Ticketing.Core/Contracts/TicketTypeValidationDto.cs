using Ticketing.Core.Money;

namespace Ticketing.Core.Contracts;

/// <summary>
/// TicketType snapshot từ Catalog — chỉ chứa field cần cho Booking validate.
/// MinPerOrder/MaxPerOrder nullable nếu không được cấu hình (fallback về 1/999999).
/// </summary>
/// <param name="Currency">
/// Currency của event sở hữu hạng vé. Booking chụp nó vào order và dùng nó để quy đổi
/// <paramref name="Price"/> sang minor unit — không đoán, không dùng hằng "VND".
/// </param>
public sealed record TicketTypeValidationDto(
    Guid TicketTypeId,
    Guid ShowId,
    string Name,
    decimal Price,
    string Currency,
    int? MinPerOrder,
    int? MaxPerOrder,
    bool IsActive,
    DateTime? SalesStartAt,
    DateTime? SalesEndAt);