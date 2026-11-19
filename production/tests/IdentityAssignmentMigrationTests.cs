using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Identity.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class IdentityAssignmentMigrationTests
{
    [PostgresFact]
    public async Task FreshSchema_BackfillsNullAssignmentTimes_PreservesExistingTimes_AndAddsNotNullDefaults()
    {
        var databaseName = $"identity_migration_{Guid.NewGuid():N}";
        var template = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve());
        var adminConnectionString = new NpgsqlConnectionStringBuilder(template.ConnectionString)
        {
            Database = "postgres"
        };
        var testConnectionString = new NpgsqlConnectionStringBuilder(template.ConnectionString)
        {
            Database = databaseName
        };

        await using (var admin = new NpgsqlConnection(adminConnectionString.ConnectionString))
        {
            await admin.OpenAsync();
            await using var createDatabase = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
            await createDatabase.ExecuteNonQueryAsync();
        }

        try
        {
            var options = new DbContextOptionsBuilder<IdentityDbContext>()
                .UseNpgsql(testConnectionString.ConnectionString)
                .Options;
            var userId = Guid.NewGuid();
            var nullRoleId = Guid.NewGuid();
            var preservedRoleId = Guid.NewGuid();
            var nullPermissionId = Guid.NewGuid();
            var preservedPermissionId = Guid.NewGuid();
            var forwardFixRoleId = Guid.NewGuid();
            var forwardFixPermissionId = Guid.NewGuid();
            var assignedByTicks = DateTime.UtcNow.AddDays(-3).Ticks;
            var assignedBy = new DateTime(assignedByTicks - assignedByTicks % 10, DateTimeKind.Utc);

            await using (var db = new IdentityDbContext(options))
            {
                await db.Database.MigrateAsync("20261118100400_AddUserRoleUniqueIndexes");

                db.Users.Add(new UserEntity
                {
                    Id = userId,
                    ExternalSubject = $"migration-test-{userId:N}",
                    Status = "active"
                });
                db.Roles.AddRange(
                    new RoleEntity { Id = nullRoleId, Name = $"null-role-{nullRoleId:N}", Scope = "global" },
                    new RoleEntity { Id = preservedRoleId, Name = $"old-role-{preservedRoleId:N}", Scope = "global" });
                db.Permissions.AddRange(
                    new PermissionEntity { Id = nullPermissionId, Key = $"migration.null.{nullPermissionId:N}", Module = "test", Scope = "global" },
                    new PermissionEntity { Id = preservedPermissionId, Key = $"migration.old.{preservedPermissionId:N}", Module = "test", Scope = "global" });
                await db.SaveChangesAsync();

                await db.Database.ExecuteSqlRawAsync("ALTER TABLE identity.user_roles ALTER COLUMN assigned_at DROP NOT NULL");
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at DROP NOT NULL");

                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO identity.user_roles (id, user_id, role_id, assigned_at)
                    VALUES ({Guid.NewGuid()}, {userId}, {nullRoleId}, NULL),
                           ({Guid.NewGuid()}, {userId}, {preservedRoleId}, {assignedBy});
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO identity.user_permissions (id, user_id, permission_id, effect, assigned_at)
                    VALUES ({Guid.NewGuid()}, {userId}, {nullPermissionId}, 'allow', NULL),
                           ({Guid.NewGuid()}, {userId}, {preservedPermissionId}, 'allow', {assignedBy});
                    """);

                await db.Database.MigrateAsync("20261118100500_AlignUserAssignmentColumns");

                var nullRoleTime = await ReadAssignmentTimeAsync(db, "user_roles", "role_id", nullRoleId);
                var preservedRoleTime = await ReadAssignmentTimeAsync(db, "user_roles", "role_id", preservedRoleId);
                var nullPermissionTime = await ReadAssignmentTimeAsync(db, "user_permissions", "permission_id", nullPermissionId);
                var preservedPermissionTime = await ReadAssignmentTimeAsync(db, "user_permissions", "permission_id", preservedPermissionId);

                Assert.True(nullRoleTime >= assignedBy);
                Assert.Equal(assignedBy, preservedRoleTime);
                Assert.True(nullPermissionTime >= assignedBy);
                Assert.Equal(assignedBy, preservedPermissionTime);

                await AssertAssignmentColumnIsRequiredWithDefaultAsync(db, "user_roles");
                await AssertAssignmentColumnIsRequiredWithDefaultAsync(db, "user_permissions");

                // Simulate an existing database where the previous migration is recorded and
                // the assignment columns still contain nulls, then verify the forward fix repairs it.
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE identity.user_roles ALTER COLUMN assigned_at DROP NOT NULL");
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at DROP NOT NULL");
                db.Roles.Add(new RoleEntity { Id = forwardFixRoleId, Name = $"forward-role-{forwardFixRoleId:N}", Scope = "global" });
                db.Permissions.Add(new PermissionEntity { Id = forwardFixPermissionId, Key = $"migration.forward.{forwardFixPermissionId:N}", Module = "test", Scope = "global" });
                await db.SaveChangesAsync();

                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO identity.user_roles (id, user_id, role_id, assigned_at)
                    VALUES ({Guid.NewGuid()}, {userId}, {forwardFixRoleId}, NULL);
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO identity.user_permissions (id, user_id, permission_id, effect, assigned_at)
                    VALUES ({Guid.NewGuid()}, {userId}, {forwardFixPermissionId}, 'allow', NULL);
                    """);

                await db.Database.MigrateAsync();

                Assert.True((await ReadAssignmentTimeAsync(db, "user_roles", "role_id", forwardFixRoleId)) >= assignedBy);
                Assert.True((await ReadAssignmentTimeAsync(db, "user_permissions", "permission_id", forwardFixPermissionId)) >= assignedBy);
                await AssertAssignmentColumnIsRequiredWithDefaultAsync(db, "user_roles");
                await AssertAssignmentColumnIsRequiredWithDefaultAsync(db, "user_permissions");
                await db.Database.MigrateAsync();
            }
        }
        finally
        {
            await using var admin = new NpgsqlConnection(adminConnectionString.ConnectionString);
            await admin.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = @databaseName AND pid <> pg_backend_pid();
                """, admin);
            cleanup.Parameters.AddWithValue("databaseName", databaseName);
            await cleanup.ExecuteNonQueryAsync();
            await using var dropDatabase = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\"", admin);
            await dropDatabase.ExecuteNonQueryAsync();
        }
    }

    private static async Task<DateTime> ReadAssignmentTimeAsync(
        IdentityDbContext db,
        string table,
        string keyColumn,
        Guid key)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT assigned_at FROM identity.{table} WHERE {keyColumn} = @key";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "key";
        parameter.Value = key;
        command.Parameters.Add(parameter);
        await db.Database.OpenConnectionAsync();
        try
        {
            var value = await command.ExecuteScalarAsync();
            return Assert.IsType<DateTime>(value);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task AssertAssignmentColumnIsRequiredWithDefaultAsync(IdentityDbContext db, string table)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT is_nullable, column_default
            FROM information_schema.columns
            WHERE table_schema = 'identity' AND table_name = @table AND column_name = 'assigned_at';
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("NO", reader.GetString(0));
            Assert.Contains("now()", reader.GetString(1), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
