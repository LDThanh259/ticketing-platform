using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class IdentityUserStoreMigrationTests
{
    [PostgresFact]
    public Task FreshBootstrap_CanStoreMfaForCanonicalUser() => VerifyAsync("fresh");

    [PostgresFact]
    public Task LegacyStores_PreserveDataAndRetargetForeignKeys() => VerifyAsync("legacy");

    [PostgresFact]
    public Task PopulatedCanonicalStores_SurviveEmptyLegacyStores() => VerifyAsync("canonical");

    [PostgresFact]
    public Task ConflictingStores_StopWithoutLosingData() => VerifyAsync("conflict");

    private static async Task VerifyAsync(string scenario)
    {
        var name = $"identity_stores_{Guid.NewGuid():N}";
        var adminOptions = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve()) { Database = "postgres" };
        var options = new NpgsqlConnectionStringBuilder(adminOptions.ConnectionString) { Database = name };
        await using var admin = new NpgsqlConnection(adminOptions.ConnectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin))
            await create.ExecuteNonQueryAsync();
        try
        {
            await using var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                .UseNpgsql(options.ConnectionString).Options);
            await identity.Database.MigrateAsync();
            await using var auth = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
                .UseNpgsql(options.ConnectionString).Options);
            await auth.Database.MigrateAsync("20261118100300_WidenOpenIddictColumns");
            var userId = Guid.NewGuid();
            identity.Users.Add(new UserEntity { Id = userId, ExternalSubject = userId.ToString(), Status = "active" });
            await identity.SaveChangesAsync();
            if (scenario is "legacy" or "conflict")
            {
                await auth.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO auth.users (id, email_confirmed, phone_number_confirmed, two_factor_enabled,
                        lockout_enabled, access_failed_count) VALUES ({userId}, true, false, true, false, 0);
                    INSERT INTO auth.user_tokens VALUES ({userId}, '[AspNetUserStore]', 'AuthenticatorKey', 'preserved-key');
                    INSERT INTO auth.user_logins VALUES ('external', 'provider-key', 'Provider', {userId});
                    INSERT INTO auth.user_claims (user_id, claim_type, claim_value) VALUES ({userId}, 'test', 'preserved-claim');
                    """);
            }
            if (scenario is "canonical" or "conflict")
            {
                await auth.Database.ExecuteSqlRawAsync("CREATE TABLE identity.user_tokens (LIKE auth.user_tokens INCLUDING ALL)");
                await auth.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO identity.user_tokens VALUES ({userId}, '[AspNetUserStore]', 'AuthenticatorKey', 'canonical-key');
                    """);
            }
            if (scenario == "conflict")
            {
                var error = await Assert.ThrowsAsync<PostgresException>(() => auth.Database.MigrateAsync());
                Assert.Contains("Both auth.user_tokens and identity.user_tokens", error.MessageText);
                Assert.Equal("preserved-key", await ScalarAsync(auth, "SELECT value FROM auth.user_tokens"));
                Assert.Equal("canonical-key", await ScalarAsync(auth, "SELECT value FROM identity.user_tokens"));
                Assert.Equal("auth.user_claims", await ScalarAsync(auth, "SELECT to_regclass('auth.user_claims')::text"));
                return;
            }
            await auth.Database.MigrateAsync();
            await auth.Database.MigrateAsync();
            Assert.Equal(0L, await ScalarAsync(auth, "SELECT count(*) FROM information_schema.tables WHERE table_schema='auth' AND table_name IN ('user_tokens','user_claims','user_logins')"));
            Assert.Equal(3L, await ScalarAsync(auth, "SELECT count(*) FROM pg_constraint WHERE contype='f' AND conrelid IN ('identity.user_tokens'::regclass,'identity.user_claims'::regclass,'identity.user_logins'::regclass) AND confrelid='identity.users'::regclass"));
            if (scenario == "legacy")
            {
                Assert.Equal("preserved-key", await ScalarAsync(auth, "SELECT value FROM identity.user_tokens"));
                Assert.Equal("preserved-claim", await ScalarAsync(auth, "SELECT claim_value FROM identity.user_claims"));
                Assert.Equal("provider-key", await ScalarAsync(auth, "SELECT provider_key FROM identity.user_logins"));
            }
            if (scenario == "canonical")
                Assert.Equal("canonical-key", await ScalarAsync(auth, "SELECT value FROM identity.user_tokens"));
            // A user absent from auth.users can now save authenticator and recovery tokens.
            auth.Set<IdentityUserToken<Guid>>().Add(new() { UserId = userId, LoginProvider = "[AspNetUserStore]", Name = "RecoveryCodes", Value = "test-recovery" });
            auth.Set<IdentityUserClaim<Guid>>().Add(new() { UserId = userId, ClaimType = "new", ClaimValue = "claim" });
            await auth.SaveChangesAsync();
            await identity.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM identity.users WHERE id={userId}");
            Assert.Equal(0L, await ScalarAsync(auth, "SELECT count(*) FROM identity.user_tokens"));
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{name}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task<object?> ScalarAsync(DbContext db, string sql)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            return await command.ExecuteScalarAsync();
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }
}
