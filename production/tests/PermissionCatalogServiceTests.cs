using Ticketing.Core.Exceptions;
using Ticketing.Identity.Infrastructure;
using Xunit;

public sealed class PermissionCatalogServiceTests
{
    private readonly InMemoryRbacStore _store = new();
    private readonly InMemoryPermissionService _permissions;

    public PermissionCatalogServiceTests() => _permissions = new InMemoryPermissionService(_store);

    [Fact]
    public async Task Update_PreservesPermissionIdentityAndReplacesItsKey()
    {
        var created = await _permissions.CreateAsync(
            new CreatePermissionRequest("demo.reports.read", "demo", "global", "Old label"));

        var updated = await _permissions.UpdateAsync(created.Id,
            new UpdatePermissionRequest("demo.reports.view", "reports", "global", "New label"));

        Assert.Equal(created.Id, updated.Id);
        Assert.Equal("demo.reports.view", updated.Key);
        Assert.Equal("reports", updated.Module);
        Assert.True(updated.UpdatedAt >= created.UpdatedAt);
        Assert.Null(await _permissions.GetByKeyAsync("demo.reports.read"));
        Assert.Equal(updated.Id, (await _permissions.GetByKeyAsync("demo.reports.view"))!.Id);
    }

    [Fact]
    public async Task Update_RejectsDuplicateKeysAndSeedPermissions()
    {
        var first = await _permissions.CreateAsync(new CreatePermissionRequest("demo.first", "demo"));
        await _permissions.CreateAsync(new CreatePermissionRequest("demo.second", "demo"));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _permissions.UpdateAsync(first.Id, new UpdatePermissionRequest("demo.second", "demo")));

        var builtIn = await _permissions.CreateAsync(
            new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        Assert.True(builtIn.IsBuiltIn);
        await Assert.ThrowsAsync<ConflictException>(() =>
            _permissions.UpdateAsync(builtIn.Id, new UpdatePermissionRequest("custom.read", "identity", "global")));
        await Assert.ThrowsAsync<ConflictException>(() => _permissions.DeleteAsync(builtIn.Id));
    }

    [Fact]
    public async Task Delete_RefusesGrantedPermissionsAndAllowsUnusedCustomPermissions()
    {
        var permission = await _permissions.CreateAsync(new CreatePermissionRequest("demo.reports.read", "demo"));
        var roleId = Guid.NewGuid();
        _store.RolePermissions[roleId] = new SortedSet<Guid> { permission.Id };

        await Assert.ThrowsAsync<ConflictException>(() => _permissions.DeleteAsync(permission.Id));
        Assert.NotNull(await _permissions.GetByKeyAsync(permission.Key));

        _store.RolePermissions.TryRemove(roleId, out _);
        await _permissions.DeleteAsync(permission.Id);
        Assert.Null(await _permissions.GetByKeyAsync(permission.Key));
    }

    [Fact]
    public async Task Update_RejectsScopeChangesWhilePermissionHasAssignments()
    {
        var permission = await _permissions.CreateAsync(new CreatePermissionRequest("demo.reports.read", "demo", "global"));
        var roleId = Guid.NewGuid();
        _store.RolePermissions[roleId] = new SortedSet<Guid> { permission.Id };

        await Assert.ThrowsAsync<ConflictException>(() =>
            _permissions.UpdateAsync(permission.Id,
                new UpdatePermissionRequest(permission.Key, permission.Module, "organization")));
    }
}
