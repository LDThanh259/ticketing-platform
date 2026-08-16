using System.Collections.Concurrent;
using Npgsql;

namespace Ticketing.Infrastructure.Auditing;

public class InMemoryAuditLogWriter : IAuditLogWriter
{
    private readonly ConcurrentQueue<AuditLogEntry> _entries = new();

    public IReadOnlyCollection<AuditLogEntry> Entries => _entries.ToArray();

    public Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }

    public Task WriteInTransactionAsync(
        AuditLogEntry entry,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct = default)
    {
        return WriteAsync(entry, ct);
    }
}
