using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Exceptions;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Outbox;
using Xunit;

public class AdminUserServiceTests
{
    private readonly InMemoryRbacStore _rbac = new();
    private readonly InMemoryUserStore _store;
    private readonly InMemorySessionStore _sessions = new();
    private readonly RecordingCache _cache = new();
    private readonly InMemoryUserAdminService _svc;

    public AdminUserServiceTests()
    {
        _store = new InMemoryUserStore(_rbac);
        _svc = new InMemoryUserAdminService(_store, _sessions, new Lazy<IPermissionCache>(() => _cache));
    }

    private Guid NewUser(string? subject = null) =>
        _store.Seed(Guid.NewGuid(), "active", externalSubject: subject).Id;

    private async Task<string> SaveSessionAsync(Guid userId)
    {
        var secret = SessionTokenGenerator.NewSecret();
        await _sessions.SaveAsync(new SessionData
        {
            SessionId = secret,
            UserId = userId,
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        return secret;
    }

    [Fact]
    public async Task CreateByAdmin_CreatesPendingUnconfirmedUser_WithPassword()
    {
        var created = await _svc.CreateByAdminAsync(" Person@Example.COM ", "Temp!234", " Person ", Guid.NewGuid());

        Assert.Equal("person@example.com", created.Email);
        Assert.Equal("Person", created.DisplayName);
        Assert.Equal("pending", created.Status);
        Assert.False(created.EmailConfirmed);
        Assert.True(_store.Passwords.TryGetValue(created.Id, out var password));
        Assert.Equal("Temp!234", password);
    }

    [Fact]
    public async Task CreateByAdmin_DuplicateEmail_ThrowsConflict()
    {
        await _svc.CreateByAdminAsync("duplicate@example.com", "Temp!234", null, Guid.NewGuid());

        await Assert.ThrowsAsync<ConflictException>(
            () => _svc.CreateByAdminAsync("DUPLICATE@example.com", "Temp!234", null, Guid.NewGuid()));
    }

    [Fact]
    public async Task CreateByAdmin_WeakPasswordOrInvalidEmail_ThrowsValidation()
    {
        await Assert.ThrowsAsync<ValidationException>(
            () => _svc.CreateByAdminAsync("weak@example.com", "weak", null, Guid.NewGuid()));
        await Assert.ThrowsAsync<ValidationException>(
            () => _svc.CreateByAdminAsync("not-an-email", "Temp!234", null, Guid.NewGuid()));
    }

    [Fact]
    public async Task Get_ReturnsSeededUser()
    {
        var id = NewUser("sub-1");

        var user = await _svc.GetAsync(id);

        Assert.NotNull(user);
        Assert.Equal(id, user!.Id);
        Assert.Equal("sub-1", user.ExternalSubject);
        Assert.Equal("active", user.Status);
        Assert.Equal(1, user.RowVersion);
    }

    [Fact]
    public async Task Get_MissingUser_ReturnsNull()
    {
        var user = await _svc.GetAsync(Guid.NewGuid());
        Assert.Null(user);
    }

    [Fact]
    public async Task List_ReturnsAllUsers()
    {
        NewUser();
        NewUser();

        var users = await _svc.ListAsync();

        Assert.Equal(2, users.Count);
    }

    [Fact]
    public async Task Search_FiltersSortsAndPagesWithOverallStatusCounts()
    {
        var newer = _store.Seed(Guid.NewGuid(), email: "z@example.com", displayName: "Zoe");
        var older = _store.Seed(Guid.NewGuid(), email: "a@example.com", displayName: "Alice", status: "locked");
        _store.Users[newer.Id] = newer with { FailedLoginCount = 4 };
        _store.Users[older.Id] = older with { FailedLoginCount = 1 };

        var first = await _svc.SearchAsync("example.com", "", "name", false, 1, 1);
        var second = await _svc.SearchAsync("example.com", "", "name", false, 2, 1);
        var filtered = await _svc.SearchAsync("alice", "locked", "created", true, 1, 20);

        Assert.Equal(2, first.Matched);
        Assert.Equal(older.Id, first.Items.Single().Id);
        Assert.Equal(newer.Id, second.Items.Single().Id);
        Assert.Equal(2, first.Total);
        Assert.Equal(1, first.Active);
        Assert.Equal(1, first.Locked);
        Assert.Equal(1, filtered.Matched);
        Assert.Equal(older.Id, filtered.Items.Single().Id);
    }

    [Fact]
    public async Task Search_ClampsPageAfterResultsShrink()
    {
        _store.Seed(Guid.NewGuid(), email: "one@example.com", displayName: "One");
        _store.Seed(Guid.NewGuid(), email: "two@example.com", displayName: "Two");

        var page = await _svc.SearchAsync("example.com", "", "created", true, 20, 1);

        Assert.Equal(2, page.Matched);
        Assert.Equal(2, page.Page);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task Update_ChangesProfile_AndBumpsRowVersion()
    {
        var id = NewUser();
        var row = _store.Get(id)!;

        var updated = await _svc.UpdateAsync(id, new UserUpdateRequest("New Name", "n@example.com", row.RowVersion), Guid.NewGuid());

        Assert.Equal("New Name", updated.DisplayName);
        Assert.Equal("n@example.com", updated.Email);
        Assert.Equal(row.RowVersion + 1, updated.RowVersion);
    }

    [Fact]
    public async Task Update_WithStaleRowVersion_ThrowsConflict()
    {
        var id = NewUser();
        var row = _store.Get(id)!;

        await _svc.UpdateAsync(id, new UserUpdateRequest("x", null, row.RowVersion), Guid.NewGuid());

        await Assert.ThrowsAsync<ConflictException>(
            () => _svc.UpdateAsync(id, new UserUpdateRequest("y", null, row.RowVersion), Guid.NewGuid()));
    }

    [Fact]
    public async Task Update_MissingUser_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => _svc.UpdateAsync(Guid.NewGuid(), new UserUpdateRequest("x", null, 1), Guid.NewGuid()));
    }

    [Fact]
    public async Task Lock_SetsLockedStatus_AndInvalidatesCache()
    {
        var id = NewUser();

        var locked = await _svc.LockAsync(id, TimeSpan.FromMinutes(30), "spam", Guid.NewGuid());

        Assert.Equal("locked", locked.Status);
        Assert.NotNull(locked.LockedUntil);
        Assert.Equal("spam", locked.LockReason);
        Assert.Contains(id, _cache.Invalidated);
    }

    [Fact]
    public async Task Lock_BannedUser_ThrowsConflict()
    {
        var id = _store.Seed(Guid.NewGuid(), "banned").Id;

        await Assert.ThrowsAsync<ConflictException>(
            () => _svc.LockAsync(id, TimeSpan.FromMinutes(5), null, Guid.NewGuid()));
    }

    [Fact]
    public async Task Lock_MissingUser_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => _svc.LockAsync(Guid.NewGuid(), TimeSpan.FromMinutes(5), null, Guid.NewGuid()));
    }

    [Fact]
    public async Task Lock_OwnAccount_ThrowsValidation()
    {
        var id = NewUser();

        await Assert.ThrowsAsync<ValidationException>(
            () => _svc.LockAsync(id, TimeSpan.FromMinutes(5), null, id));
    }

    [Fact]
    public async Task Unlock_ClearsLock()
    {
        var id = NewUser();
        await _svc.LockAsync(id, TimeSpan.FromMinutes(10), "reason", Guid.NewGuid());

        var unlocked = await _svc.UnlockAsync(id, Guid.NewGuid());

        Assert.Equal("active", unlocked.Status);
        Assert.Null(unlocked.LockedUntil);
        Assert.Null(unlocked.LockReason);
    }

    [Fact]
    public async Task Ban_RevokesSessions_AndInvalidatesCache()
    {
        var id = NewUser();
        var secret = await SaveSessionAsync(id);

        var banned = await _svc.BanAsync(id, "abuse", Guid.NewGuid());

        Assert.Equal("banned", banned.Status);
        Assert.Equal("abuse", banned.BanReason);
        Assert.Null(await _sessions.GetAsync(secret));
        Assert.Contains(id, _cache.Invalidated);
    }

    [Fact]
    public async Task Ban_OwnAccount_ThrowsValidation()
    {
        var id = NewUser();

        await Assert.ThrowsAsync<ValidationException>(() => _svc.BanAsync(id, null, id));
    }

    [Fact]
    public async Task Unban_BannedUser_Activates()
    {
        var id = _store.Seed(Guid.NewGuid(), "banned", banReason: "abuse").Id;

        var unbanned = await _svc.UnbanAsync(id, Guid.NewGuid());

        Assert.Equal("active", unbanned.Status);
        Assert.Null(unbanned.BanReason);
    }

    [Fact]
    public async Task Unban_ActiveUser_IsIdempotent()
    {
        var id = NewUser();

        var result = await _svc.UnbanAsync(id, Guid.NewGuid());

        Assert.Equal("active", result.Status);
        Assert.DoesNotContain(id, _cache.Invalidated);
    }

    [Fact]
    public async Task Disable_RevokesSessions()
    {
        var id = NewUser();
        var secret = await SaveSessionAsync(id);

        var disabled = await _svc.DisableAsync(id, "offboarding", Guid.NewGuid());

        Assert.Equal("disabled", disabled.Status);
        Assert.Null(await _sessions.GetAsync(secret));
        Assert.Contains(id, _cache.Invalidated);
    }

    [Fact]
    public async Task Enable_DisabledUser_Activates()
    {
        var id = NewUser();
        await _svc.DisableAsync(id, null, Guid.NewGuid());

        var enabled = await _svc.EnableAsync(id, Guid.NewGuid());

        Assert.Equal("active", enabled.Status);
    }

    [Fact]
    public async Task Enable_BannedUser_ThrowsConflict()
    {
        var id = _store.Seed(Guid.NewGuid(), "banned").Id;

        await Assert.ThrowsAsync<ConflictException>(() => _svc.EnableAsync(id, Guid.NewGuid()));
    }

    [Fact]
    public async Task ConfirmEmailManually_UnconfirmedDisabledUser_ActivatesAndConfirmsEmail()
    {
        var id = _store.Seed(Guid.NewGuid(), "disabled", email: "pending@example.com", emailConfirmed: false).Id;

        var confirmed = await _svc.ConfirmEmailManuallyAsync(id, Guid.NewGuid());

        Assert.True(confirmed.EmailConfirmed);
        Assert.Equal("active", confirmed.Status);
        Assert.Contains(id, _cache.Invalidated);
    }

    [Fact]
    public async Task ConfirmEmailManually_PendingUser_ActivatesAndConfirmsEmail()
    {
        var id = _store.Seed(Guid.NewGuid(), "pending", email: "newuser@example.com", emailConfirmed: false).Id;

        var confirmed = await _svc.ConfirmEmailManuallyAsync(id, Guid.NewGuid());

        Assert.True(confirmed.EmailConfirmed);
        Assert.Equal("active", confirmed.Status);
        Assert.Contains(id, _cache.Invalidated);
    }

    [Fact]
    public async Task ConfirmEmailManually_PendingUser_EnqueuesAccountActivatedEvent()
    {
        var outbox = new InMemoryOutboxRepository();
        var svc = new InMemoryUserAdminService(
            _store,
            _sessions,
            new Lazy<IPermissionCache>(() => _cache),
            audit: null,
            outbox);
        var id = _store.Seed(
            Guid.NewGuid(),
            "pending",
            email: "notify@example.com",
            displayName: "Notify User",
            emailConfirmed: false).Id;

        var confirmed = await svc.ConfirmEmailManuallyAsync(id, Guid.NewGuid());
        var messages = await outbox.ClaimPendingAsync(10);

        Assert.Equal("active", confirmed.Status);
        var message = Assert.Single(messages);
        Assert.Equal(IdentityEventTypes.AccountActivatedManually, message.EventType);
        Assert.Equal(id.ToString("D"), message.AggregateId);
        Assert.Contains("notify@example.com", message.PayloadJson);
        Assert.Contains("Notify User", message.PayloadJson);
        Assert.DoesNotContain("token", message.PayloadJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConfirmEmailManually_AlreadyConfirmedUser_IsIdempotent()
    {
        var id = _store.Seed(Guid.NewGuid(), "active", email: "done@example.com", emailConfirmed: true).Id;
        var before = _store.Get(id)!;

        var confirmed = await _svc.ConfirmEmailManuallyAsync(id, Guid.NewGuid());

        Assert.True(confirmed.EmailConfirmed);
        Assert.Equal(before.RowVersion, confirmed.RowVersion);
        Assert.DoesNotContain(id, _cache.Invalidated);
    }

    [Fact]
    public async Task ConfirmEmailManually_BannedUser_ThrowsConflict()
    {
        var id = _store.Seed(Guid.NewGuid(), "banned", email: "banned@example.com", emailConfirmed: false).Id;

        await Assert.ThrowsAsync<ConflictException>(() => _svc.ConfirmEmailManuallyAsync(id, Guid.NewGuid()));
    }

    [Fact]
    public async Task RevokeSessions_RemovesAllSessions()
    {
        var id = NewUser();
        var secrets = new[]
        {
            await SaveSessionAsync(id),
            await SaveSessionAsync(id),
            await SaveSessionAsync(id)
        };

        var result = await _svc.RevokeSessionsAsync(id, Guid.NewGuid());

        Assert.Equal("active", result.Status);
        foreach (var secret in secrets)
        {
            Assert.Null(await _sessions.GetAsync(secret));
        }
    }

    [Fact]
    public async Task Ban_IsVisibleToStatusService_WhenStoresAreShared()
    {
        var rbac = new InMemoryRbacStore();
        var store = new InMemoryUserStore(rbac);
        var sessions = new InMemorySessionStore();
        var cache = new RecordingCache();
        var admin = new InMemoryUserAdminService(store, sessions, new Lazy<IPermissionCache>(() => cache));
        var status = new InMemoryUserStatusService(store);
        var id = store.Seed(Guid.NewGuid(), "active", externalSubject: "sub").Id;

        await admin.BanAsync(id, null, Guid.NewGuid());

        var result = await status.CheckAccessAsync(id);
        Assert.True(result.IsBlocked);
        Assert.Equal("banned", result.Status);
    }

    [Fact]
    public async Task Provisioning_ImportsUserIntoKnownUsers_SoRoleAssignmentWorks()
    {
        var rbac = new InMemoryRbacStore();
        var store = new InMemoryUserStore(rbac);
        var provisioning = new InMemoryUserProvisioningService(store);
        var roles = new InMemoryRoleService(rbac);
        var userRoles = new InMemoryUserRoleService(rbac);

        var provisioned = await provisioning.FindOrCreateAsync("oidc-sub-1", "a@b.c", "Alice");
        var role = await roles.CreateAsync(new CreateRoleRequest("customer", null, "global"));

        await userRoles.AssignAsync(provisioned.UserId, role.Id, null, null);

        var assignments = await userRoles.ListForUserAsync(provisioned.UserId);
        Assert.Single(assignments);
    }

    [Fact]
    public async Task Provisioning_PreSeededSubject_UsesExistingId()
    {
        var provisioning = new InMemoryUserProvisioningService();
        var userId = Guid.NewGuid();
        provisioning.Users["user1"] = userId;

        var result = await provisioning.FindOrCreateAsync("user1", null, null);

        Assert.Equal(userId, result.UserId);
        Assert.Equal("active", result.Status);
    }

    private sealed class RecordingCache : IPermissionCache
    {
        public List<Guid> Invalidated { get; } = new();

        public Task<UserPermissionSet> GetUserPermissionSetAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new UserPermissionSet(userId, orgId, new Dictionary<string, IReadOnlyList<string>>()));

        public void InvalidateUserAsync(Guid userId) => Invalidated.Add(userId);
        public void InvalidatePermissionAsync(string permissionKey) { }
    }
}
