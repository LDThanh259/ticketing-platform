namespace Ticketing.Admission.Domain;

/// <summary>
/// Vòng đời của một cổng soát vé.
/// </summary>
/// <remarks>
/// Phase 9 chỉ có hai trạng thái và KHÔNG có "đã xoá": cổng đã dùng cho check-in là dữ liệu
/// đối soát, nên cách vô hiệu hoạ duy nhất là <see cref="Inactive"/> — xem <see cref="Gate"/>.
/// </remarks>
public enum GateStatus
{
    /// <summary>Cổng đang hoạt động: được cấp phân công và được quét vé.</summary>
    Active = 0,

    /// <summary>
    /// Cổng đã ngừng: không cấp phân công mới, không nhận scan. Dòng check-in cũ VẪN còn và
    /// vẫn đọc được (đối soát "ai đã vào cổng này" không được mất).
    /// </summary>
    Inactive = 1
}

/// <summary>
/// Cổng soát vé của MỘT show (D8 — Admission sở hữu, đóng khoảng trống cổng ở mục 12.1).
///
/// <para><b>Vì sao gate thuộc show chứ không thuộc venue.</b> Một venue phục vụ nhiều tổ chức,
/// nên venue không suy ra được tổ chức. Ngược lại, gate là hạ tầng của một suất diễn cụ thể:
/// mỗi suất có bố trí cổng riêng, và nhân viên được phân công theo (show, gate). Bám vào show
/// là bám vào thứ duy nhất dẫn tới tổ chức: show → event → organization.</para>
///
/// <para><b>Không lưu OrganizationId.</b> Tổ chức được SUY RA qua
/// <c>IShowOrganizationResolver</c> (show → event → organization), không nhân bản vào gate.
/// Nhân bản sẽ tạo ra hai nguồn sự thật cho cùng một câu hỏi và chỉ cần một lần migrate sai là
/// chúng lệch nhau — còn FK tới show thì DB tự bảo đảm tính đúng đắn của dữ liệu.</para>
///
/// <para><b>Không xoá cứng.</b> Không có endpoint xoá và FK từ <c>check_ins</c>/<c>check_in_assignments</c>
/// là Restrict: cổng đã có lịch sử check-in là dữ liệu đối soát cửa, mất là mất vĩnh viễn và
/// không dựng lại được từ vé. Cách duy nhất để ngừng dùng cổng là <see cref="GateStatus.Inactive"/>.</para>
/// </summary>
public sealed class Gate
{
    /// <summary>Khóa chính; đây chính là <c>gateId</c> mà scanner gửi lên khi quét vé.</summary>
    public Guid Id { get; set; }

    /// <summary>Show sở hữu cổng. FK mềm về Catalog (Admission không tham chiếu DbContext của
    /// Catalog), nhưng cứng về phía Admission: mọi dòng tham chiếu cổng đều phải khớp ShowId.</summary>
    public Guid ShowId { get; set; }

    /// <summary>
    /// Mã cổng hiển thị, duy nhất TRONG SHOW (unique trên <c>(ShowId, Code)</c>). Đây là thứ
    /// nhân viên đọc trên biển cổng; <see cref="Id"/> là id kỹ thuật, không để lộ ra ngoài.
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Tên đầy đủ để hiển thị (ví dụ "Cổng A — khu vực VIP").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Trạng thái hoạt động; xem <see cref="GateStatus"/>.</summary>
    public GateStatus Status { get; set; } = GateStatus.Active;

    /// <summary>Người Operations tạo cổng — cùng ý với <c>GrantedBy</c> của phân công.</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>Lúc tạo (clock của server).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Lần cập nhật gần nhất (kích hoạt/vô hiệu hoá).</summary>
    public DateTime UpdatedAt { get; set; }
}
