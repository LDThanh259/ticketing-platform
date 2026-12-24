namespace Ticketing.Admission.Domain;

/// <summary>Kết quả một lần quét vé được lưu. Phase 9 chỉ lưu kết quả <see cref="Accepted"/>.</summary>
public enum CheckInOutcome
{
    /// <summary>Vé hợp lệ và chưa từng quét — đã vào cổng.</summary>
    Accepted = 0
}

/// <summary>Cách vé được nhận vào cổng.</summary>
public enum CheckInMethod
{
    /// <summary>Máy quét online đọc mã QR đã ký.</summary>
    Qr = 0,

    /// <summary>Lượt quét offline được đồng bộ lên sau.</summary>
    Offline = 1,

    /// <summary>Ban tổ chức check-in hộ từ trang quản lý sự kiện, không có QR và không gắn cổng.</summary>
    Manual = 2
}

/// <summary>
/// Một lần quét vé được chấp nhận (ADMISSION-001).
///
/// <para><b>Chỉ lưu kết quả Accepted.</b> Các lần quét bị từ chối (vé đã dùng, vé thu hồi,
/// sai show, token hỏng) KHÔNG sinh dòng ở đây: chúng đi vào audit log + metrics (D13: không
/// lưu raw token/PII từng lần từ chối). Hệ quả: unique index trên <c>TicketId</c> là trùng
/// tuyệt đối, không cần partial index.</para>
///
/// <para><b>Snapshot ghế chép từ vé</b> (D9/D1) để scanner hiển thị ngay tại cổng mà không
/// gọi Ticketing. Ghế KHÔNG nằm trong QR. <c>SeatLabel</c>/<c>SectionId</c> null nghĩa là
/// "vé không có snapshot" — KHÔNG nghĩa là GA (xem <c>TicketStateSnapshot</c>).</para>
///
/// <para><b>Không PII</b>: không tên, email, số điện thoại, không token QR, không chữ ký.</para>
/// </summary>
public sealed class CheckIn
{
    /// <summary>Khóa chính (UUID, sinh ở tầng ứng dụng để idempotent).</summary>
    public Guid Id { get; set; }

    /// <summary>Vé được quét. FK thật sang <c>tickets</c> (bảng do Ticketing sở hữu).</summary>
    public Guid TicketId { get; set; }

    /// <summary>Show mà vé thuộc về; đồng thời là scope của assignment.</summary>
    public Guid ShowId { get; set; }

    /// <summary>
    /// Cổng soát vé. FK composite <c>(GateId, ShowId)</c> sang bảng <c>gates</c> của Admission:
    /// dòng lịch sử chỉ được trỏ tới cổng của đúng show này, và cổng đã dùng không xoá được
    /// (Restrict) nên dữ liệu đối soát cửa không mất. Null chỉ khi <see cref="Method"/> là
    /// <see cref="CheckInMethod.Manual"/>: check-in thủ công không đi qua cổng nào.
    /// </summary>
    public Guid? GateId { get; set; }

    /// <summary>Cách vé được nhận: QR online, đồng bộ offline hay Ban tổ chức check-in thủ công.</summary>
    public CheckInMethod Method { get; set; } = CheckInMethod.Qr;

    /// <summary>Staff đã quét, hoặc người của Ban tổ chức check-in thủ công (user id nội bộ, không phải email).</summary>
    public Guid StaffUserId { get; set; }

    /// <summary>Snapshot ghế lúc phát hành (D9); null nếu vé không có snapshot.</summary>
    public string? SeatLabel { get; set; }

    /// <summary>Section của ghế; null nếu vé không có snapshot.</summary>
    public Guid? SectionId { get; set; }

    /// <summary>Kết quả quét (Phase 9 chỉ ghi Accepted).</summary>
    public CheckInOutcome Outcome { get; set; } = CheckInOutcome.Accepted;

    /// <summary>Thời điểm nhận vé, lấy từ DB (<c>SELECT NOW()</c>) chứ không lấy đồng hồ app.</summary>
    public DateTime CheckedInAt { get; set; }

    /// <summary>Correlation id của request, để support tra log mà không cần lưu PII.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>Offline queue event that currently wins earliest-scan resolution, if any.</summary>
    public Guid? SourceEventId { get; set; }
}

/// <summary>Short lived audit record for each authenticated online scan request.</summary>
public sealed class ScanAttempt
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }
    public Guid GateId { get; set; }
    public Guid StaffUserId { get; set; }
    public Guid? TicketId { get; set; }
    public string Outcome { get; set; } = "";
    public string TokenFingerprint { get; set; } = "";
    public string? DeviceId { get; set; }
    public string? ClientIp { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime AttemptedAt { get; set; }
}
