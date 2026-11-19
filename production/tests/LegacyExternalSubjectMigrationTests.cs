using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Identity.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Regression cover for RepairLegacyExternalSubject: AddCutoverState used the email as
/// a placeholder subject, and that value must be replaced without touching real IdP
/// subjects or rows whose canonical subject is already taken by another user.
/// </summary>
public sealed class LegacyExternalSubjectMigrationTests
{
    private const string BeforeRepair = "20261119100000_EnsureUserAssignmentInvariant";
    private const string AfterRepair = "20261119110000_RepairLegacyExternalSubject";

    [PostgresFact]
    public async Task Repair_ReplacesEmailPlaceholderSubject_AndLeavesOtherSubjectsAlone()
    {
        var databaseName = $"identity_subject_{Guid.NewGuid():N}";
        var template = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve());
        var adminConnectionString = new NpgsqlConnectionStringBuilder(template.ConnectionString) { Database = "postgres" };
        var testConnectionString = new NpgsqlConnectionStringBuilder(template.ConnectionString) { Database = databaseName };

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
            await using var db = new IdentityDbContext(options);

            await db.Database.MigrateAsync(BeforeRepair);

            var placeholderId = Guid.NewGuid();
            var idpId = Guid.NewGuid();
            var localId = Guid.NewGuid();
            var takenId = Guid.NewGuid();
            var holderId = Guid.NewGuid();

            db.Users.AddRange(
                // Subject placeholder do AddCutoverState sinh ra.
                User(placeholderId, "legacy.placeholder@example.test", "legacy.placeholder@example.test"),
                // Subject thật của IdP: không được thay.
                User(idpId, "kc|11111111-2222-3333-4444-555555555555", "idp@example.test"),
                // Subject local đã đúng dạng id::text.
                User(localId, localId.ToString(), "local@example.test"),
                // id::text của hàng này đang do hàng khác giữ: phải bỏ qua để không
                // vi phạm unique index users_external_subject_uq.
                User(takenId, "taken@example.test", "taken@example.test"),
                User(holderId, takenId.ToString(), "holder@example.test"));

            await db.SaveChangesAsync();

            await db.Database.MigrateAsync(AfterRepair);

            var subjects = await db.Users.AsNoTracking().ToDictionaryAsync(user => user.Id);

            Assert.Equal(placeholderId.ToString(), subjects[placeholderId].ExternalSubject);
            Assert.Equal("kc|11111111-2222-3333-4444-555555555555", subjects[idpId].ExternalSubject);
            Assert.Equal(localId.ToString(), subjects[localId].ExternalSubject);
            Assert.Equal("taken@example.test", subjects[takenId].ExternalSubject);
            Assert.Equal(takenId.ToString(), subjects[holderId].ExternalSubject);
        }
        finally
        {
            await using var admin = new NpgsqlConnection(adminConnectionString.ConnectionString);
            await admin.OpenAsync();
            await using var dropDatabase = new NpgsqlCommand(
                $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", admin);
            await dropDatabase.ExecuteNonQueryAsync();
        }
    }

    private static UserEntity User(Guid id, string externalSubject, string email) => new()
    {
        Id = id,
        ExternalSubject = externalSubject,
        Email = email,
        DisplayName = "Migration test",
        Status = "active"
    };
}