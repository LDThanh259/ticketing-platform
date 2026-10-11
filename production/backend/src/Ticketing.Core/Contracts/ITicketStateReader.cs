namespace Ticketing.Core.Contracts;

/// <summary>
/// Trạng thái vé nhìn từ ngoài module Ticketing.
///
/// <para><b>Không có <c>Used</c>/<c>CheckedIn</c> (D11).</b> Phase 9 để Admission sở hữu
/// trạng thái "đã quét": Ticketing không biết vé đã qua cổng, và Admission không đổi
/// trạng thái vé. Wallet vì thế không hiển thị <c>used</c> trong Phase 9 — đây là hệ quả
/// trực tiếp của D11, không phải thiếu sót.</para>
/// </summary>
public enum TicketState
{
    /// <summary>Vé đã phát hành và còn hiệu lực.</summary>
    Issued = 0,

    /// <summary>Vé đã bị thu hồi (TICKETING-003: refund hoặc thu hồi thủ công).</summary>
    Revoked = 1
}

/// <summary>
/// Trạng thái vé tối thiểu mà Admission được phép biết (Prompt 6 yêu cầu đúng bốn trường
/// cộng ghế/section theo D9).
///
/// <para><b>Không PII</b>: không email, không tên, không số điện thoại, không dữ liệu
/// thanh toán. Admission chỉ cần biết vé còn hiệu lực và thuộc show nào.</para>
///
/// <para><b>Ghế có thể <c>null</c> vì ba lý do khác nhau</b> và không được suy ra từ null:
/// vé GA, vé reserved còn mới chưa chụp snapshot, hoặc vé phát hành trước khi có D9.
/// Check-in không được coi null là "GA" — nó chỉ hiển thị seat khi có giá trị.</para>
/// </summary>
/// <param name="TicketId">Id vé.</param>
/// <param name="ShowId">Show mà vé thuộc về — cơ sở chặn nhầm show (D1 WrongShow).</param>
/// <param name="State">Trạng thái do Ticketing sở hữu.</param>
/// <param name="TokenVersion">Đồng hồ chống tái sử dụng; tăng mỗi lần thu hồi.</param>
/// <param name="SeatLabel">Nhãn ghế nếu có snapshot (D9), ngược lại null.</param>
/// <param name="SectionId">Section nếu có snapshot (D9), ngược lại null.</param>
public sealed record TicketStateSnapshot(
    Guid TicketId,
    Guid ShowId,
    TicketState State,
    int TokenVersion,
    string? SeatLabel,
    Guid? SectionId,
    string? EventName = null,
    DateTime? ShowStartAt = null,
    string? VenueName = null,
    DateTime? RevokedAt = null);

/// <summary>
/// Ticketing → Admission: đọc trạng thái vé qua contract công khai.
///
/// <para>Admission KHÔNG được chạm repository/DbContext của Ticketing. Implementation đăng ký
/// trong <c>AddTicketingModule</c>.</para>
/// </summary>
public interface ITicketStateReader
{
    /// <summary>
    /// Trạng thái vé theo id, hoặc <c>null</c> khi vé không tồn tại.
    ///
    /// <para>Đây là lớp đọc KHÔNG khóa (dùng cho hiển thị, log, chẩn đoán). Khi sắp ghi
    /// check-in, phải dùng <see cref="ITicketStateGuard"/> để serialize với lệnh thu hồi
    /// của Ticketing — nếu không, có race giữa "quét vé" và "refund vé".</para>
    /// </summary>
    Task<TicketStateSnapshot?> GetSnapshotAsync(
        Guid ticketId, CancellationToken cancellationToken = default);
}
