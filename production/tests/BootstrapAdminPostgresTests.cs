using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class BootstrapAdminPostgresTests
{
    [PostgresFact]
    public async Task ConcurrentBootstrap_CreatesOneUserAndAssignment_WithAndWithoutUserManager()
    {
        var databaseName = $"mvprem_bootstrap_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve())
        {
            Database = databaseName, Pooling = false
        };
        var adminConnection = new NpgsqlConnectionStringBuilder(connection.ConnectionString) { Database = "postgres" };
        await using var admin = new NpgsqlConnection(adminConnection.ConnectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin))
            await create.ExecuteNonQueryAsync();

        try
        {
            var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connection.ConnectionString).Options;
            await using var db = new IdentityDbContext(options);
            await db.Database.MigrateAsync();
            var roleId = Guid.NewGuid();
            db.Roles.Add(new RoleEntity { Id = roleId, Name = "admin", Scope = "global" });
            await db.SaveChangesAsync();

            using var services = new ServiceCollection()
                .AddLogging()
                .AddDbContext<AuthDbContext>(builder => builder.UseNpgsql(connection.ConnectionString))
                .AddIdentityCore<ApplicationUser>()
                .AddEntityFrameworkStores<AuthDbContext>()
                .Services.BuildServiceProvider();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connection.ConnectionString
            }).Build();

            foreach (var withUserManager in new[] { false, true })
            {
                var email = withUserManager ? "auth-admin@example.test" : "sql-admin@example.test";
                var service = new PostgresBootstrapAdminService(configuration,
                    new TicketingIdentityOptions { BootstrapAdminEmail = email },
                    withUserManager ? services.GetRequiredService<IServiceScopeFactory>() : null);

                await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => service.BootstrapAsync()));

                var user = Assert.Single(await db.Users.AsNoTracking().Where(u => u.Email == email).ToListAsync());
                Assert.Equal(user.Id.ToString(), user.ExternalSubject);
                Assert.Equal(1, await db.UserRoles.CountAsync(r => r.UserId == user.Id && r.RoleId == roleId && r.OrgId == null));
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
