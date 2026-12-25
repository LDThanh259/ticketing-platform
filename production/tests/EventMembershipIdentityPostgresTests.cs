using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// SQL thật của luồng thành viên BTC sau M01: <c>membership_generation</c> chỉ tăng khi quay lại
/// sau khi rời, <c>suspended_at</c> đi đúng với trạng thái tạm ngưng.
/// </summary>
public sealed class EventMembershipIdentityPostgresTests
{
    [PostgresFact]
    public async Task StatusTransitionsKeepGenerationAndSuspendedAtConsistent()
    {
        var databaseName = $"event_membership_identity_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve()) { Database = databaseName, Pooling = false };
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

            var orgId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            db.Organizations.Add(new OrganizationEntity { Id = orgId, LegalName = "Org", DisplayName = "Org", Slug = "org" });
            db.Users.Add(new UserEntity { Id = userId, ExternalSubject = userId.ToString(), Email = "member@example.test" });
            await db.SaveChangesAsync();

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connection.ConnectionString
            }).Build();
            var service = new PostgresOrganizationMembershipService(configuration, new AllowAllDecisions());
            var actor = Guid.NewGuid();

            var member = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actor);
            Assert.Equal((1, (DateTime?)null), await ReadAsync(db, orgId, userId));

            var suspended = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("suspended", member.RowVersion), actor);
            var (generation, suspendedAt) = await ReadAsync(db, orgId, userId);
            Assert.Equal(1, generation);
            Assert.NotNull(suspendedAt);

            var restored = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("active", suspended.RowVersion), actor);
            Assert.Equal((1, (DateTime?)null), await ReadAsync(db, orgId, userId));

            var left = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", restored.RowVersion), actor);
            Assert.Equal((1, (DateTime?)null), await ReadAsync(db, orgId, userId));

            var back = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("active", left.RowVersion), actor);
            Assert.Equal((2, (DateTime?)null), await ReadAsync(db, orgId, userId));

            await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", back.RowVersion), actor);
            await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId, "suspended"), actor);
            (generation, suspendedAt) = await ReadAsync(db, orgId, userId);
            Assert.Equal(3, generation);
            Assert.NotNull(suspendedAt);

            // Check constraint chặn dữ liệu lệch nếu có luồng nào ghi thẳng bỏ qua helper.
            var violation = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
                "UPDATE identity.organization_members SET status='active' WHERE org_id={0} AND user_id={1}", orgId, userId));
            Assert.Equal("23514", violation.SqlState);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    /// <summary>
    /// Truy vấn gom "ai trong tổ chức có quyền X" cho danh sách quản lý kế thừa: vai trò tổ chức
    /// hoặc gán trực tiếp; deny trực tiếp thắng; người tạm ngưng, vai trò ở tổ chức khác không tính.
    /// </summary>
    [PostgresFact]
    public async Task ListActiveUserIdsWithPermission_MatchesPerUserRules()
    {
        var databaseName = $"event_membership_perm_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve()) { Database = databaseName, Pooling = false };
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

            var (orgId, otherOrg) = (Guid.NewGuid(), Guid.NewGuid());
            db.Organizations.Add(new OrganizationEntity { Id = orgId, LegalName = "Org", DisplayName = "Org", Slug = "org" });
            db.Organizations.Add(new OrganizationEntity { Id = otherOrg, LegalName = "Other", DisplayName = "Other", Slug = "other" });
            Guid NewUser(string name)
            {
                var id = Guid.NewGuid();
                db.Users.Add(new UserEntity { Id = id, ExternalSubject = id.ToString(), Email = $"{name}@example.test" });
                return id;
            }
            var (byRole, byGrant, denied, suspended, elsewhere, plain) =
                (NewUser("role"), NewUser("grant"), NewUser("denied"), NewUser("suspended"), NewUser("elsewhere"), NewUser("plain"));
            var permission = new PermissionEntity { Id = Guid.NewGuid(), Key = "test.events.manage.org", Module = "catalog", Scope = "organization" };
            var role = new RoleEntity { Id = Guid.NewGuid(), Name = "test-manager", Scope = "organization" };
            db.Permissions.Add(permission);
            db.Roles.Add(role);
            db.RolePermissions.Add(new RolePermissionEntity { RoleId = role.Id, PermissionId = permission.Id });
            await db.SaveChangesAsync();

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connection.ConnectionString
            }).Build();
            var service = new PostgresOrganizationMembershipService(configuration, new AllowAllDecisions(), identityOptions: new global::Ticketing.Identity.TicketingIdentityOptions());
            var actor = Guid.NewGuid();
            foreach (var user in new[] { byRole, byGrant, denied, elsewhere, plain })
                await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(user), actor);
            await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(suspended, "suspended"), actor);
            await service.AddMemberAsync(otherOrg, new AddOrganizationMemberRequest(elsewhere), actor);

            foreach (var (user, org) in new[] { (byRole, orgId), (denied, orgId), (suspended, orgId), (elsewhere, otherOrg) })
                db.UserRoles.Add(new UserRoleEntity { Id = Guid.NewGuid(), UserId = user, RoleId = role.Id, OrgId = org });
            db.UserPermissions.Add(new UserPermissionEntity { Id = Guid.NewGuid(), UserId = byGrant, PermissionId = permission.Id, OrgId = orgId });
            db.UserPermissions.Add(new UserPermissionEntity { Id = Guid.NewGuid(), UserId = denied, PermissionId = permission.Id, OrgId = orgId, Effect = "deny" });
            await db.SaveChangesAsync();

            var allowed = await service.ListActiveUserIdsWithPermissionAsync(orgId, permission.Key);
            Assert.Equal(new[] { byRole, byGrant }.OrderBy(x => x), allowed.OrderBy(x => x));
            Assert.Empty(await service.ListActiveUserIdsWithPermissionAsync(orgId, "test.unknown.permission"));
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task<(int Generation, DateTime? SuspendedAt)> ReadAsync(IdentityDbContext db, Guid orgId, Guid userId)
    {
        var row = await db.OrganizationMembers.AsNoTracking().SingleAsync(m => m.OrgId == orgId && m.UserId == userId);
        return (row.MembershipGeneration, row.SuspendedAt);
    }

    private sealed class AllowAllDecisions : global::Ticketing.Core.Contracts.IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
