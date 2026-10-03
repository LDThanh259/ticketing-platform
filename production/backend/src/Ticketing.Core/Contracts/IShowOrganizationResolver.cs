namespace Ticketing.Core.Contracts;

/// <summary>
/// Truy vết tổ chức sở hữu của một suất diễn (show).
///
/// <para><b>Vì sao cần.</b> Admission cấp phân công quét vé theo (staff, show, cổng). Nếu chỉ
/// kiểm "người gọi có quyền trong tổ chức từ header" thì người quản lý ở tổ chức A vẫn cấp
/// được phân công trỏ tới show của tổ chức B — khi đó nhân viên A quét vé của show B. Header
/// nói rõ <i>người gọi</i> thuộc tổ chức nào, không nói <i>đối tượng</i> thuộc tổ chức nào.</para>
///
/// <para>Interface đặt ở shared kernel vì Admission không được tham chiếu Catalog (xem
/// <c>AdmissionArchitectureTests</c>); Catalog đăng ký implementation, test thay fake —
/// cùng pattern với <see cref="IShowAccessibilityChecker"/>.</para>
///
/// <para><b>Giờ đã đủ để trả lời cho cả cổng.</b> Cổng thuộc đúng một show
/// (bảng <c>gates</c> của Admission), nên truy vết tổ chức của một cổng là truy vết tổ chức
/// của show đó — cùng một contract này, không cần contract riêng cho gate.</para>
/// </summary>
public interface IShowOrganizationResolver
{
    /// <returns>
    /// Guid tổ chức sở hữu show, hoặc <c>null</c> khi show không tồn tại (hoặc show mồ côi,
    /// không còn event cha — dữ liệu hỏng, cũng phải coi như không xác minh được).
    /// </returns>
    Task<Guid?> GetOrganizationIdAsync(Guid showId, CancellationToken cancellationToken = default);
}