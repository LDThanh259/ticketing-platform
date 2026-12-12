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
    DateTime? SalesEndAt,

    /// <summary>
    /// D10a: section của hạng vé reserved, null = GA. Booking chụp giá trị này vào allocation
    /// lúc tạo order nên lúc phát hành không phải tra lại. Đặt cuối và có default để không
    /// phá vỡ nơi gọi cũ.
    /// </summary>
    Guid? SeatMapSectionId = null,
    bool IsOnSale = false,
    string? EventName = null,
    DateTime? ShowStartAt = null,
    string? VenueName = null,
    string? VenueProvince = null,
    string? VenueDistrict = null,
    string? VenueWard = null,
    string? VenueAddressDetail = null,
    Guid? EventId = null,
    DateTime? ShowEndAt = null)
{
    public bool IsSellableAt(DateTime utcNow) => IsOnSale
        && (!SalesStartAt.HasValue || utcNow >= SalesStartAt.Value.ToUniversalTime())
        && (!SalesEndAt.HasValue || utcNow < SalesEndAt.Value.ToUniversalTime());
}
