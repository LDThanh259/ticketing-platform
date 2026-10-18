using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ticketing.Infrastructure.Persistence;

/// <summary>
/// Transaction xuyên module Inventory + Booking dùng 1 NpgsqlConnection + 1 transaction (ADR-006).
/// Tạo connection + transaction duy nhất, enlist cả 2 DbContext vào cùng transaction.
/// Lifetime: Scoped (1 transaction per request).
///
/// Trạng thái (NEN_TANG-005): theo dõi rõ NotStarted/Begun/Completed/RolledBack để
///   - KHÔNG rollback sau commit (rollback sau commit là no-op — tránh exception "transaction completed"
///     khi code sau commit (vd notification) throw và rơi vào catch);
///   - commit/rollback lặp lại là no-op (idempotent);
///   - dispose chỉ rollback transaction còn ĐANG hoạt động (chưa commit/rollback).
/// </summary>
public interface ICrossModuleUnitOfWork : IAsyncDisposable
{
    /// <summary>Mở connection + transaction, trả về DB now.</summary>
    Task<DateTime> BeginAsync(CancellationToken ct);

    /// <summary>Gắn DbContext vào transaction đã mở.</summary>
    void Enlist(DbContext context);

    /// <summary>Commit transaction. No-op nếu đã commit/rollback.</summary>
    Task CommitAsync(CancellationToken ct);

    /// <summary>
    /// Rollback transaction. No-op nếu transaction đã commit (không rollback sau commit)
    /// hoặc đã rollback.
    /// </summary>
    Task RollbackAsync(CancellationToken ct);

    /// <summary>True nếu transaction đã commit thành công.</summary>
    bool IsCompleted { get; }

    /// <summary>NpgsqlConnection đang dùng (null nếu chưa Begin).</summary>
    NpgsqlConnection? Connection { get; }

    /// <summary>NpgsqlTransaction đang dùng (null nếu chưa Begin hoặc đã kết thúc).</summary>
    NpgsqlTransaction? Transaction { get; }
}

public sealed class CrossModuleUnitOfWork : ICrossModuleUnitOfWork, IAsyncDisposable
{
    private enum State { NotStarted, Begun, Completed, RolledBack }

    private readonly string _connectionString;
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;
    private State _state = State.NotStarted;
    private bool _disposed;

    public bool IsCompleted => _state == State.Completed;

    public NpgsqlConnection? Connection => _connection;

    public NpgsqlTransaction? Transaction => _transaction;

    public CrossModuleUnitOfWork(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Postgres") ?? "";
    }

    public async Task<DateTime> BeginAsync(CancellationToken ct)
    {
        if (_state != State.NotStarted)
            throw new InvalidOperationException($"Transaction already {_state.ToString().ToLowerInvariant()}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(_connectionString);

        _connection = new NpgsqlConnection(_connectionString);
        await _connection.OpenAsync(ct);
        _transaction = await _connection.BeginTransactionAsync(ct);
        _state = State.Begun;

        await using var cmd = new NpgsqlCommand("SELECT NOW()", _connection, _transaction);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is DateTime dt ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : DateTime.UtcNow;
    }

    public void Enlist(DbContext context)
    {
        if (_state != State.Begun || _connection is null || _transaction is null)
            throw new InvalidOperationException("Call BeginAsync before Enlist.");

        context.Database.SetDbConnection(_connection);
        context.Database.UseTransaction(_transaction);
        // Không tự dispose connection — uow sở hữu vòng đời
    }

    public async Task CommitAsync(CancellationToken ct)
    {
        switch (_state)
        {
            case State.Completed:
            case State.RolledBack:
                // Idempotent: commit/rollback lặp lại không làm gì.
                return;
            case State.NotStarted:
                throw new InvalidOperationException("No transaction to commit; call BeginAsync first.");
        }

        var transaction = _transaction;
        await transaction!.CommitAsync(ct);
        await transaction.DisposeAsync();

        _transaction = null;
        _state = State.Completed;
    }

    public async Task RollbackAsync(CancellationToken ct)
    {
        switch (_state)
        {
            case State.NotStarted:
            case State.RolledBack:
            case State.Completed:
                // Không rollback sau commit — tránh lỗi trên transaction đã kết thúc.
                return;
        }

        var transaction = _transaction;
        await transaction!.RollbackAsync(ct);
        await transaction.DisposeAsync();

        _transaction = null;
        _state = State.RolledBack;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        // Dispose chỉ đóng bất kỳ transaction nào CÒN hoạt động (chưa commit/rollback)
        // để không để rò transaction; nếu đã commit/rollback thì _transaction đã null.
        if (_transaction is not null)
        {
            try
            {
                await _transaction.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                // best-effort — dispose không được throw
            }

            await _transaction.DisposeAsync();
            _transaction = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }
}
