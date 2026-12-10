using Ticketing.Identity.Infrastructure;
using Xunit;

public class AuditLogTests
{
    private readonly InMemoryAuditLogService _audit = new();
    private readonly InMemoryRbacStore _rbac = new();
    private readonly InMemoryUserStore _store;
    private readonly InMemorySessionStore _sessions = new();
    private readonly InMemoryUserAdminService _admin;

    public AuditLogTests()
    {
        _store = new InMemoryUserStore(_rbac);
        _admin = new InMemoryUserAdminService(_store, _sessions, null, _audit);
    }

    private Guid NewUser() => _store.Seed(Guid.NewGuid(), "active").Id;

    [Fact]
    public async Task Lock_WritesAuditEntry_WithActorTargetAndMetadata()
    {
        var target = NewUser();
        var actor = Guid.NewGuid();

        await _admin.LockAsync(target, TimeSpan.FromMinutes(30), "suspicious", actor);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal("user.lock", entry.Action);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal("user", entry.TargetType);
        Assert.Equal(target.ToString("N"), entry.TargetId);
        Assert.Contains("\"durationMinutes\":30", entry.MetadataJson);
        Assert.Contains("suspicious", entry.MetadataJson);
    }

    [Fact]
    public async Task Unlock_ActiveUser_IsNoOp_AndWritesNoAudit()
    {
        var target = NewUser();

        await _admin.UnlockAsync(target, Guid.NewGuid());

        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task Ban_Unban_Disable_WriteAuditEntries_InOrder()
    {
        var target = NewUser();
        var actor = Guid.NewGuid();

        await _admin.BanAsync(target, "abuse", actor);
        await _admin.UnbanAsync(target, actor);
        await _admin.DisableAsync(target, "inactive", actor);

        Assert.Equal(new[] { "user.ban", "user.unban", "user.disable" },
            _audit.Entries.Select(e => e.Action));
    }

    [Fact]
    public async Task Unban_NonBannedUser_IsNoOp_AndWritesNoAudit()
    {
        var target = NewUser();

        await _admin.UnbanAsync(target, Guid.NewGuid());

        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task RevokeSessions_WritesAuditEntry_WithActor()
    {
        var target = NewUser();
        var actor = Guid.NewGuid();

        await _admin.RevokeSessionsAsync(target, actor);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal("user.revoke_sessions", entry.Action);
        Assert.Equal(actor, entry.ActorUserId);
    }

    [Fact]
    public async Task CreateByAdmin_WritesAuditEntry_WithActor()
    {
        var actor = Guid.NewGuid();

        var created = await _admin.CreateByAdminAsync("new@example.com", "Temp!234", "New User", actor);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal("user.create", entry.Action);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal(created.Id.ToString("N"), entry.TargetId);
    }

    [Fact]
    public async Task ConfirmEmailManually_WritesAuditEntry_WithActor()
    {
        var target = _store.Seed(Guid.NewGuid(), "disabled", email: "pending@example.com", emailConfirmed: false).Id;
        var actor = Guid.NewGuid();

        await _admin.ConfirmEmailManuallyAsync(target, actor);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal("user.confirm_email", entry.Action);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal(target.ToString("N"), entry.TargetId);
    }

    [Fact]
    public async Task Enable_AfterDisable_WritesEnableAuditEntry()
    {
        var target = NewUser();
        var actor = Guid.NewGuid();

        await _admin.DisableAsync(target, null, actor);
        await _admin.EnableAsync(target, actor);

        Assert.Equal(new[] { "user.disable", "user.enable" },
            _audit.Entries.Select(e => e.Action));
    }
}

public class RbacAuditTests
{
    private readonly InMemoryAuditLogService _audit = new();
    private readonly InMemoryRbacStore _store = new();
    private readonly InMemoryRoleService _roles;
    private readonly InMemoryPermissionService _permissions;
    private readonly InMemoryUserRoleService _userRoles;
    private readonly InMemoryUserPermissionService _userPermissions;

    public RbacAuditTests()
    {
        _roles = new InMemoryRoleService(_store);
        _permissions = new InMemoryPermissionService(_store);
        _userRoles = new InMemoryUserRoleService(_store, null, _audit);
        _userPermissions = new InMemoryUserPermissionService(_store, null, _audit);
    }

    private Guid NewUser()
    {
        var userId = Guid.NewGuid();
        _store.KnownUsers[userId] = 1;
        return userId;
    }

    [Fact]
    public async Task AssignRemoveRole_WritesAuditEntries_WithActorAndRoleId()
    {
        var user = NewUser();
        var role = (await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"))).Id;
        var actor = Guid.NewGuid();

        await _userRoles.AssignAsync(user, role, null, actor);
        await _userRoles.RemoveAsync(user, role, null, default, actor);

        var entries = _audit.Entries.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal("role.assign", entries[0].Action);
        Assert.Equal("role.remove", entries[1].Action);
        Assert.Equal(actor, entries[0].ActorUserId);
        Assert.Equal(user.ToString("N"), entries[1].TargetId);
        Assert.Contains($"\"roleId\":\"{role}\"", entries[0].MetadataJson);
    }

    [Fact]
    public async Task AssignSameRoleTwice_WritesSingleAuditEntry()
    {
        var user = NewUser();
        var role = (await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"))).Id;

        await _userRoles.AssignAsync(user, role, null, Guid.NewGuid());
        await _userRoles.AssignAsync(user, role, null, Guid.NewGuid());

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal("role.assign", entry.Action);
    }

    [Fact]
    public async Task RemoveUngrantedRole_WritesNoAudit()
    {
        var user = NewUser();
        var role = (await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"))).Id;

        await _userRoles.RemoveAsync(user, role, null, default, Guid.NewGuid());

        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AssignRemovePermission_WritesAuditEntries_WithEffect()
    {
        var user = NewUser();
        var perm = (await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"))).Id;
        var actor = Guid.NewGuid();

        await _userPermissions.AssignAsync(user, perm, null, "allow", actor);
        await _userPermissions.RemoveAsync(user, perm, null, default, actor);

        var entries = _audit.Entries.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal("permission.assign", entries[0].Action);
        Assert.Contains("\"effect\":\"allow\"", entries[0].MetadataJson);
        Assert.Equal("permission.remove", entries[1].Action);
        Assert.Equal(actor, entries[1].ActorUserId);
    }

    [Fact]
    public async Task RemoveUngrantedPermission_WritesNoAudit()
    {
        var user = NewUser();
        var perm = (await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"))).Id;

        await _userPermissions.RemoveAsync(user, perm, null, default, Guid.NewGuid());

        Assert.Empty(_audit.Entries);
    }
}