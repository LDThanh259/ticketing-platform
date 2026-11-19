using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Identity.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Regression cover for RepairLegacyExternalSubject. The email ended up in
/// external_subject through two producers — the AddCutoverState backfill and bug F2, where
/// the issued <c>sub</c> was the email and provisioning wrote it back. Both must be
/// repaired, while real IdP subjects, rows already carrying their canonical id, and rows
/// whose canonical id is taken by another user stay untouched. A row whose
/// legacy_keycloak_subject is also the email is the one case where the IdP itself issues an
/// email as its subject, so the guard must skip it.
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
            var idpEmailSubjectId = Guid.NewGuid();
            var idpSubjectPlaceholderId = Guid.NewGuid();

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
                User(holderId, takenId.ToString(), "holder@example.test"),
                // Subject = email, và legacy_keycloak_subject cũng là email đó: IdP thật sự
                // dùng email làm sub — KHÔNG được sửa.
                User(idpEmailSubjectId, "idp.email@example.test", "idp.email@example.test"),
                // Subject = email nhưng legacy subject là UUID của Keycloak: placeholder
                // do F2, phải được sửa.
                User(idpSubjectPlaceholderId, "f2.placeholder@example.test", "f2.placeholder@example.test"));

            await db.SaveChangesAsync();

            // legacy_keycloak_subject không nằm trong model EF (cột do raw SQL quản lý),
            // nên phải set trực tiếp để kiểm chứng nhánh guard của migration.
            await SetLegacySubjectAsync(db, idpEmailSubjectId, "idp.email@example.test");
            await SetLegacySubjectAsync(db, idpSubjectPlaceholderId, "kc|22222222-3333-4444-5555-666666666666");

            await db.Database.MigrateAsync(AfterRepair);

            var subjects = await db.Users.AsNoTracking().ToDictionaryAsync(user => user.Id);

            Assert.Equal(placeholderId.ToString(), subjects[placeholderId].ExternalSubject);
            Assert.Equal("kc|11111111-2222-3333-4444-555555555555", subjects[idpId].ExternalSubject);
            Assert.Equal(localId.ToString(), subjects[localId].ExternalSubject);
            Assert.Equal("taken@example.test", subjects[takenId].ExternalSubject);
            Assert.Equal(takenId.ToString(), subjects[holderId].ExternalSubject);
            // IdP dùng email làm sub: guard legacy_keycloak_subject phải chặn migration.
            Assert.Equal("idp.email@example.test", subjects[idpEmailSubjectId].ExternalSubject);
            // Cùng dạng placeholder nhưng legacy subject là UUID: vẫn phải sửa.
            Assert.Equal(idpSubjectPlaceholderId.ToString(), subjects[idpSubjectPlaceholderId].ExternalSubject);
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

    private static async Task SetLegacySubjectAsync(IdentityDbContext db, Guid userId, string subject)
    {
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE identity.users SET legacy_keycloak_subject = {0} WHERE id = {1}::uuid",
            subject,
            userId.ToString());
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