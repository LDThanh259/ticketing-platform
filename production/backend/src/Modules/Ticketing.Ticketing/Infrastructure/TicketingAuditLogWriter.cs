using Ticketing.Infrastructure.Auditing;

namespace Ticketing.Ticketing.Infrastructure;

/// <summary>
/// Ghi vết thu hồi vé của Ticketing (D15) vào bảng <c>audit_logs</c> chung của platform.
///
/// <para>Cùng lý do và cùng đánh đổi với <c>AdmissionAuditLogWriter</c>: một luồng audit duy
/// nhất là thứ Ops/Security đọc được. Đổi lại đây là phụ thuộc schema giữa module — Identity
/// đổi cột thì Ticketing hỏng theo; đã ghi ở report Phase 9.</para>
/// </summary>
public sealed class TicketingAuditLogWriter(string? connectionString = null)
    : PostgresAuditLogWriterBase(connectionString)
{
    protected override string TableName => "identity.audit_logs";
}