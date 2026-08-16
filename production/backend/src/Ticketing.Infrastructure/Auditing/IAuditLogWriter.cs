using Npgsql;

namespace Ticketing.Infrastructure.Auditing;

public interface IAuditLogWriter
{
    Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default);

    Task WriteInTransactionAsync(
        AuditLogEntry entry,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct = default);
}
