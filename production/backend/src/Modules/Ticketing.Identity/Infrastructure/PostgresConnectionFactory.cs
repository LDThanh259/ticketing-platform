using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Shared Npgsql connection factory for Identity module Postgres services.</summary>
public static class PostgresConnectionFactory
{
    public static async Task<NpgsqlConnection> OpenAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required.");
        }

        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}