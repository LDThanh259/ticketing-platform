using Microsoft.EntityFrameworkCore;
using Ticketing.Identity.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class IdentitySchemaTests
{
    [Fact]
    public void Model_ContainsAllIdentityTables()
    {
        var model = CreateContext().Model;

        Assert.NotNull(model.FindEntityType(typeof(UserEntity)));
        Assert.NotNull(model.FindEntityType(typeof(SessionEntity)));
        Assert.NotNull(model.FindEntityType(typeof(OrganizationEntity)));
        Assert.NotNull(model.FindEntityType(typeof(OrganizationMemberEntity)));
        Assert.NotNull(model.FindEntityType(typeof(RoleEntity)));
        Assert.NotNull(model.FindEntityType(typeof(PermissionEntity)));
        Assert.NotNull(model.FindEntityType(typeof(RolePermissionEntity)));
        Assert.NotNull(model.FindEntityType(typeof(UserRoleEntity)));
        Assert.NotNull(model.FindEntityType(typeof(UserPermissionEntity)));
        Assert.NotNull(model.FindEntityType(typeof(AuditLogEntity)));
        Assert.NotNull(model.FindEntityType(typeof(OutboxEventEntity)));
    }

    [Fact]
    public void UserEntity_HasLifecycleAndLockFields()
    {
        var entity = CreateContext().Model.FindEntityType(typeof(UserEntity))!;

        Assert.NotNull(entity.FindProperty("LockedUntil"));
        Assert.NotNull(entity.FindProperty("LockReason"));
        Assert.NotNull(entity.FindProperty("BanReason"));
        Assert.NotNull(entity.FindProperty("FailedLoginCount"));
        Assert.NotNull(entity.FindProperty("LastFailedLoginAt"));
        Assert.NotNull(entity.FindProperty("LastLoginAt"));
        Assert.NotNull(entity.FindProperty("RowVersion"));
        Assert.NotNull(entity.FindProperty("UpdatedAt"));
    }

    [Fact]
    public void UserRoles_HasUniqueIndexes_PreventingDuplicateAssignments()
    {
        var entity = CreateContext().Model.FindEntityType(typeof(UserRoleEntity))!;
        var uniqueIndexes = entity.GetIndexes()
            .Where(i => i.IsUnique)
            .Select(i => string.Join(",", i.Properties.Select(p => p.GetColumnName())))
            .OrderBy(x => x)
            .ToArray();

        Assert.Contains("user_id,role_id", uniqueIndexes);         // global: org_id IS NULL
        Assert.Contains("user_id,role_id,org_id", uniqueIndexes);  // org-scoped: org_id IS NOT NULL
    }

    private static IdentityDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=model_build_only;Username=postgres;Password=postgres")
            .Options;
        return new IdentityDbContext(options);
    }
}

