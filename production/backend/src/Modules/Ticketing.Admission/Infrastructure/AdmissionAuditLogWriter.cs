using Ticketing.Infrastructure.Auditing;

namespace Ticketing.Admission.Infrastructure;

/// <summary>
/// Ghi vết thao tác nâng quyền của Admission (cấp/thu hồi phân công cổng) vào bảng
/// <c>audit_logs</c> chung của platform.
///
/// <para><b>Vì sao dùng chung bảng với Identity:</b> một dòng audit rải theo module thì mỗi
/// module một chỗ, và bản "ai đổi quyền gì, lúc nào" phải ghép tay từ nhiều bảng — mà mỗi bảng
/// có thể bị xoá theo retention riêng. Một luồng audit duy nhất là thứ Ops/Security thực sự đọc
/// được. Đổi lại Admission ghi vào bảng do Identity tạo: đây là phụ thuộc schema, ghi rõ ở
/// report Phase 9; nếu owner muốn tách module thì tách bảng, không tách luồng đọc.</para>
///
/// <para>Không dùng cho từng lần quét vé: bảng <c>check_ins</c> đã là vết của scan (actor,
/// thời điểm, show, cổng, kết quả, correlation id) và ghi thêm một dòng audit cho mỗi vé là
/// tăng độ trễ ở cổng để lấy thông tin vốn đã có ở chỗ khác.</para>
/// </summary>
public sealed class AdmissionAuditLogWriter(string? connectionString = null)
    : PostgresAuditLogWriterBase(connectionString)
{
    protected override string TableName => "identity.audit_logs";
}