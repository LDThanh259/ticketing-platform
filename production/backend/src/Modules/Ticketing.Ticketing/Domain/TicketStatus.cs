namespace Ticketing.Ticketing.Domain;

/// <summary>
/// Vòng đời vé ở module Ticketing.
///
/// <para>TICKETING-003 chỉ thêm <see cref="Revoked"/>. Cột lưu dạng chuỗi nên mở rộng enum
/// không cần migration cho dữ liệu đang có.</para>
///
/// <para><b>Không</b> có trạng thái <c>CheckedIn</c> ở đây: theo phương án D11 mà agent đề
/// xuất (chưa chốt), Admission sở hữu trạng thái đã dùng và Ticketing KHÔNG ghi đè trạng
/// thái vé khi check-in. Vé chỉ chuyển sang <see cref="Revoked"/> khi bị thu hồi.</para>
/// </summary>
public enum TicketStatus
{
    /// <summary>Đã phát hành, còn hiệu lực (trừ khi đã check-in — trạng thái đó do Admission giữ).</summary>
    Issued = 0,

    /// <summary>Đã bị thu hồi: không dùng lại được, mọi QR cũ vô hiệu vì <c>TokenVersion</c> tăng.</summary>
    Revoked = 1
}