using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Ticketing.InventoryBooking.Tests;

internal static class PostgresTestDatabase
{
    public static async Task TruncateAsync(DbContext db)
    {
        var tables = db.Model.GetEntityTypes()
            .Select(entity => new { Schema = entity.GetSchema(), Name = entity.GetTableName() })
            .Where(entity => entity.Name is not null)
            .Select(entity => entity.Schema is null
                ? QuoteIdentifier(entity.Name!)
                : $"{QuoteIdentifier(entity.Schema)}.{QuoteIdentifier(entity.Name!)}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (tables.Length == 0) return;

        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"TRUNCATE TABLE {string.Join(", ", tables)} RESTART IDENTITY CASCADE;";
            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static string QuoteIdentifier(string identifier) =>
        $"\"{identifier.Replace("\"", "\"\"")}\"";
}
