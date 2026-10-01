using Microsoft.Extensions.Logging;
using Npgsql;

namespace Ticketing.Infrastructure.Auditing;

/// <summary>
/// Bản ghi audit không lưu được — dùng DUY NHẤT khi không có chuỗi kết nối PostgreSQL (dev/test
/// chạy InMemory).
///
/// <para>Vì sao cần thay vì để thiếu đăng ký: endpoint và service nhận
/// <see cref="IAuditLogWriter"/> qua constructor/DI, và thiếu dịch vụ làm HỎNG endpoint table
/// hoặc hỏng DI lúc dựng app — tức mọi thứ khác chết theo trong môi trường dev. Thiếu hẳn để
/// lỗi lúc chạy là cách lỗi tệ hơn nhiều.</para>
///
/// <para>Không dùng được ở production: production luôn có PostgreSQL, nơi duy nhất
/// <c>*AuditLogWriter</c> ghi thật được đăng ký.</para>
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
        AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken ct = default) =>
        WriteAsync(entry, ct);
}