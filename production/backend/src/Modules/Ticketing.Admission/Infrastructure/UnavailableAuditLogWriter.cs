using Microsoft.Extensions.Logging;
using Ticketing.Infrastructure.Auditing;

namespace Ticketing.Admission.Infrastructure;

/// <summary>
/// Bản ghi audit không lưu được — dùng DUY NHẤT khi không có chuỗi kết nối PostgreSQL (dev/test
/// chạy InMemory).
///
/// <para>Vì sao cần thay vì để thiếu đăng ký: endpoint provisioning nhận <c>IAuditLogWriter</c>
/// làm tham số, và thiếu dịch vụ làm HỎNG endpoint table lúc dựng app — nghĩa là mọi endpoint khác
/// cũng chết theo trong môi trường dev. Thiếu hẳn để endpoint nổ lúc chạy là cách lỗi tệ hơn nhiều.</para>
///
/// <para>Không dùng được ở production: production luôn có PostgreSQL, nơi duy nhất
/// <see cref="AdmissionAuditLogWriter"/> được đăng ký.</para>
/// </summary>
public sealed class UnavailableAuditLogWriter(ILogger<UnavailableAuditLogWriter> logger)
    : IAuditLogWriter
{
    public Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        logger.LogWarning(
            "BỎ QUA audit {Action} vì môi trường này không có audit_logs (không phải PostgreSQL).",
            entry.Action);
        return Task.CompletedTask;
    }

    public Task WriteInTransactionAsync(
        AuditLogEntry entry, Npgsql.NpgsqlConnection connection, Npgsql.NpgsqlTransaction transaction,
        CancellationToken ct = default) =>
        WriteAsync(entry, ct);
}