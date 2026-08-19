using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Bảng cutover_state (key, completed_at): flag chỉ chạy đúng 1 lần.</summary>
public interface ICutoverStateStore
{
    Task<bool> IsCompletedAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Đánh dấu hoàn thành; false nếu key đã tồn tại (race an toàn multi-pod).</summary>
    Task<bool> TryMarkCompletedAsync(string key, CancellationToken cancellationToken = default);
}

public sealed class PostgresCutoverStateStore(IConfiguration configuration) : ICutoverStateStore
{
    public async Task<bool> IsCompletedAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM cutover_state WHERE key = @key);", connection);
        cmd.Parameters.AddWithValue("key", key);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
        return scalar is bool exists && exists;
    }

    public async Task<bool> TryMarkCompletedAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO cutover_state (key, completed_at) VALUES (@key, now()) ON CONFLICT (key) DO NOTHING;",
            connection);
        cmd.Parameters.AddWithValue("key", key);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
    }
}

public sealed class InMemoryCutoverStateStore : ICutoverStateStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _completed = new(StringComparer.Ordinal);

    public Task<bool> IsCompletedAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(_completed.ContainsKey(key));

    public Task<bool> TryMarkCompletedAsync(string key, CancellationToken cancellationToken = default)
    {
        var added = _completed.TryAdd(key, DateTime.UtcNow);
        return Task.FromResult(added);
    }
}