namespace Ticketing.Admission.Domain;

/// <summary>
/// Phân công quét vé (D8 Option B — Admission sở hữu, đề xuất của agent, owner chưa chốt).
///
/// <para><b>Vì sao cần bảng này.</b> Permission `admission.checkin.execute` chỉ nói "người này
/// được quét vé trong tổ chức"; nó KHÔNG nói "được quét ở show nào, cổng nào". Nếu chỉ dựa vào
/// permission, một nhân viên hợp đồng của show A sẽ quét được vé của show B. Bảng này là
/// nguồn sự thật thứ hai và là nguồn quyết định.</para>
///
/// <para><b>Không tin claim.</b> Mỗi request đọc bảng này; thu hồi (<see cref="RevokedAt"/>)
/// có hiệu lực ngay ở request kế tiếp, không cần đợi cache/claim hết hạn (D8).</para>
///
/// <para><b>Section scope chưa có.</b> Chỉ thêm khi gate model thực sự cần.</para>
///
/// <para><b>Cổng là bảng thật.</b> FK composite <c>(GateId, ShowId)</c> sang <c>gates</c>: không
/// thể cấp phân công cho cổng không tồn tại hay cổng của show khác, kể cả khi sửa dữ liệu tay.
/// <see cref="OrganizationId"/> ở đây là bản chép phạm vi đã kiểm lúc cấp — nguồn sự thật của
/// phạm vi vẫn là show (hỏi Catalog qua <c>IShowOrganizationResolver</c>).</para>
/// </summary>
public sealed class CheckInAssignment
{
    /// <summary>Khóa chính.</summary>
    public Guid Id { get; set; }

    /// <summary>User id nội bộ của staff được gán.</summary>
    public Guid StaffUserId { get; set; }

    /// <summary>Show được gán quét.</summary>
    public Guid ShowId { get; set; }

    /// <summary>Cổng được gán quét. FK composite cùng ShowId sang bảng <c>gates</c>.</summary>
    public Guid GateId { get; set; }

    /// <summary>Tổ chức sở hữu show — phạm vi để kiểm tra chéo organization (D8).</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>
    /// Lần tham gia sự kiện (bảng <c>event_members</c> của Catalog) mà ca trực này dựa vào. Null
    /// với ca cấp trước khi có nhân sự sự kiện. Không có FK vật lý vì khác module; thu hồi lần
    /// tham gia thì Admission ghi <see cref="RevokedAt"/> cho các ca trỏ tới nó.
    /// </summary>
    public Guid? EventMemberId { get; set; }

    /// <summary>Permission được cấp kèm phân công (mặc định <c>admission.checkin.execute</c>).</summary>
    public string Permission { get; set; } = "admission.checkin.execute";

    /// <summary>Bắt đầu hiệu lực.</summary>
    public DateTime ValidFrom { get; set; }

    /// <summary>Hết hiệu lực theo lịch; null = không chặn theo thời gian.</summary>
    public DateTime? ValidUntil { get; set; }

    /// <summary>Đã thu hồi; null = còn hiệu lực.</summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>Người cấp (Operations), để audit trả lời "ai cho quét vé ở cổng này".</summary>
    public Guid GrantedBy { get; set; }

    /// <summary>Lúc tạo.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Lần cập nhật gần nhất (bao gồm lúc thu hồi).</summary>
    public DateTime UpdatedAt { get; set; }
}
