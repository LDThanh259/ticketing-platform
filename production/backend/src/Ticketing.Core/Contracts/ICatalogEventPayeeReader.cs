namespace Ticketing.Core.Contracts;

/// <summary>Tài khoản nhận tiền mà ban tổ chức khai báo cho sự kiện.</summary>
public sealed record CatalogEventPayeeDto(
    string? BankName,
    string? BankBranch,
    string AccountNumber,
    string? AccountHolder);

/// <summary>
/// Catalog → Booking: tài khoản nhận chuyển khoản của sự kiện. Thông tin ngân hàng không nằm
/// trong contract công khai của Catalog; Booking chỉ đưa nó cho chủ đơn đang chờ thanh toán.
/// </summary>
public interface ICatalogEventPayeeReader
{
    /// <summary><c>null</c> khi sự kiện không tồn tại hoặc chưa khai báo số tài khoản.</summary>
    Task<CatalogEventPayeeDto?> GetPayeeAsync(Guid eventId, CancellationToken cancellationToken = default);
}
