using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ticketing.Infrastructure.Persistence;

/// <summary>
/// Transaction xuyên module Inventory + Booking dùng 1 NpgsqlConnection + 1 transaction (ADR-006).
/// Tạo connection + transaction duy nhất, enlist cả 2 DbContext vào cùng transaction.
/// Lifetime: Scoped (1 transaction per request).
/// </summary>
public interface ICrossModuleUnitOfWork : IAsyncDisposable
{
    /// <summary>Mở connection + transaction, trả về DB now.</summary>
    Task<DateTime> BeginAsync(CancellationToken ct);

    /// <summary>Gắn DbContext vào transaction đã mở.</summary>
    void Enlist(DbContext context);

    /// <summary>Commit transaction.</summary>
    Task CommitAsync(CancellationToken ct);

    /// <summary>Rollback transaction.</summary>
    Task RollbackAsync(CancellationToken ct);

    /// <summary>NpgsqlConnection đang dùng (null nếu chưa Begin).</summary>
    NpgsqlConnection? Connection { get; }

    /// <summary>NpgsqlTransaction đang dùng (null nếu chưa Begin).</summary>
    NpgsqlTransaction? Transaction { get; }
}

public sealed class CrossModuleUnitOfWork : ICrossModuleUnitOfWork, IAsyncDisposable
{
    private readonly string _connectionString;
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;
    private bool _disposed;

    public NpgsqlConnection? Connection => _connection;
    public NpgsqlTransaction? Transaction => _transaction;

    public CrossModuleUnitOfWork(IConfiguration configuration)
    {
        var cs = configuration.GetConnectionString("Postgres");
        ArgumentException.ThrowIfNullOrWhiteSpace(cs);
        _connectionString = cs;
    }

    public async Task<DateTime> BeginAsync(CancellationToken ct)
    {
        if (_connection is not null)
            throw new InvalidOperationException("Transaction already started.");

        _connection = new NpgsqlConnection(_connectionString);
        await _connection.OpenAsync(ct);
        _transaction = await _connection.BeginTransactionAsync(ct);

        await using var cmd = new NpgsqlCommand("SELECT NOW()", _connection, _transaction);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is DateTime dt ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : DateTime.UtcNow;
    }

    public void Enlist(DbContext context)
    {
        if (_connection is null || _transaction is null)
            throw new InvalidOperationException("Call BeginAsync before Enlist.");

        context.Database.SetDbConnection(_connection);
        context.Database.UseTransaction(_transaction);
        // Không tự dispose connection — uow sở hữu vòng đời
    }

    public async Task CommitAsync(CancellationToken ct)
    {
        if (_transaction is null) return;
        await _transaction.CommitAsync(ct);
    }

    public async Task RollbackAsync(CancellationToken ct)
    {
        if (_transaction is null) return;
        await _transaction.RollbackAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_transaction is not null)
            await _transaction.DisposeAsync();

        if (_connection is not null)
            await _connection.DisposeAsync();
    }
}