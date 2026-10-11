namespace Ticketing.Core.Contracts;

/// <summary>
/// D10a: đọc map version MỘT LẦN ở thời điểm tạo order.
///
/// <para>Vé phải mang map version của lúc mua, không phải của lúc phát hành: một show có
/// thể bỏ/gán lại map giữa hai thời điểm, và tra <c>Show.MapVersionId</c> hiện tại lúc
/// phát vé sẽ ghi ra map version không còn áp dụng cho ghế đó. Vì vậy Booking gọi contract
/// này một lần và chụp kết quả vào allocation.</para>
///
/// <para>Interface đặt ở Ticketing.Core để cả Catalog (implement) và Booking (consume)
/// cùng tham chiếu — cùng pattern với <see cref="ICatalogTicketTypeReader"/>. Booking KHÔNG
/// đọc DbContext của Catalog.</para>
/// </summary>
public interface ICatalogShowMapReader
{
    /// <summary>
    /// Map version của show tại thời điểm gọi, hoặc <c>null</c> khi show chưa có map.
    /// Show không tồn tại cũng trả <c>null</c> — phía gọi tự kiểm tra show có tồn tại qua
    /// hợp đồng riêng.
    /// </summary>
    Task<Guid?> GetMapVersionIdAsync(Guid showId, CancellationToken cancellationToken = default);
}
