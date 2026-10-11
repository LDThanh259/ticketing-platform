using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Ticketing.Infrastructure.Persistence;

public static class PostgresTransactionRetry
{
    private const int MaxRetries = 3;
    private static readonly Meter Meter = new("Ticketing.Transactions");
    private static readonly Counter<long> Retries = Meter.CreateCounter<long>("postgres_transaction_retries_total");
    private static readonly Counter<long> Exhausted = Meter.CreateCounter<long>("postgres_transaction_retry_exhausted_total");

    /// <summary>
    /// Retries the complete database operation in a new scope. The delegate must not call
    /// providers or perform other external side effects; persist an outbox record and dispatch
    /// after commit instead.
    /// </summary>
    public static async Task<TResult> ExecuteInFreshScopeAsync<TService, TResult>(
        IServiceScopeFactory scopeFactory,
        Func<TService, Task<TResult>> operation,
        string operationName,
        ILogger logger,
        CancellationToken ct)
        where TService : notnull
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<TService>();
                return await operation(service);
            }
            catch (Exception ex) when (TryGetRetryableSqlState(ex, out var sqlState))
            {
                if (retry >= MaxRetries)
                {
                    Exhausted.Add(1,
                        new KeyValuePair<string, object?>("operation", operationName),
                        new KeyValuePair<string, object?>("sql_state", sqlState));
                    throw;
                }

                Retries.Add(1,
                    new KeyValuePair<string, object?>("operation", operationName),
                    new KeyValuePair<string, object?>("sql_state", sqlState));
                logger.LogWarning(ex,
                    "Retrying transaction for {Operation} after PostgreSQL {SqlState} (retry {Retry}/{MaxRetries}).",
                    operationName, sqlState, retry + 1, MaxRetries);
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(20, 120) * (retry + 1)), ct);
            }
        }
    }

    public static bool IsRetryable(Exception exception) =>
        TryGetRetryableSqlState(exception, out _);

    private static bool TryGetRetryableSqlState(Exception exception, out string sqlState)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres
                && postgres.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure)
            {
                sqlState = postgres.SqlState;
                return true;
            }
        }

        sqlState = string.Empty;
        return false;
    }
}
