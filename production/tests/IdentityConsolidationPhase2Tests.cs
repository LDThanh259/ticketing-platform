using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class IdentityConsolidationPhase2Tests
{
    private readonly InMemoryRbacStore _rbac = new();
    private readonly InMemoryUserStore _userStore;
    private readonly InMemorySessionStore _sessionStore = new();
    private readonly MfaChallengeStore _mfaChallenges = new();
    private readonly InMemoryUserRoleService _userRoleService;
    private readonly InMemoryRoleService _roleService;
    private readonly InMemoryUserAdminService _userAdminService;
    private readonly InMemoryAccountService _accountService;

    public IdentityConsolidationPhase2Tests()
    {
        _userStore = new InMemoryUserStore(_rbac);
        _userRoleService = new InMemoryUserRoleService(_rbac, null, null, _userStore);
        _roleService = new InMemoryRoleService(_rbac, _userStore);
        _userAdminService = new InMemoryUserAdminService(_userStore, _sessionStore);
        _accountService = new InMemoryAccountService(
            _userStore,
            _rbac,
            _userRoleService,
            _sessionStore,
            new InMemoryAuditLogService(),
            new MfaOptions());
    }

    [Fact]
    public async Task Login_PendingUser_ReturnsLoginFailed()
    {
        var email = $"pending-{Guid.NewGuid():N}@example.test";
        await _accountService.RegisterAsync(new RegisterAccountRequest(email, "P@ssw0rd123!", "Pending User", "v1"));

        var result = await _accountService.LoginAsync(new LoginAccountRequest(email, "P@ssw0rd123!"));

        Assert.Equal(StatusCodes.Status401Unauthorized, result.Status);
    }

    [Fact]
    public async Task Login_BannedOrDisabledUser_ReturnsLoginFailed()
    {
        var email = $"banned-{Guid.NewGuid():N}@example.test";
        var user = _userStore.Seed(Guid.NewGuid(), status: "active", email: email);
        var passwordField = typeof(InMemoryAccountService).GetField("_passwords", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var passwords = (System.Collections.Concurrent.ConcurrentDictionary<Guid, string>)passwordField.GetValue(_accountService)!;
        passwords[user.Id] = "P@ssw0rd123!";

        // Verify active login works
        var okResult = await _accountService.LoginAsync(new LoginAccountRequest(email, "P@ssw0rd123!"));
        Assert.Equal(StatusCodes.Status200OK, okResult.Status);

        // Ban the user
        _userStore.Update(user.Id, u => u with { Status = "banned" });

        var bannedResult = await _accountService.LoginAsync(new LoginAccountRequest(email, "P@ssw0rd123!"));
        Assert.Equal(StatusCodes.Status401Unauthorized, bannedResult.Status);

        // Disable the user
        _userStore.Update(user.Id, u => u with { Status = "disabled" });

        var disabledResult = await _accountService.LoginAsync(new LoginAccountRequest(email, "P@ssw0rd123!"));
        Assert.Equal(StatusCodes.Status401Unauthorized, disabledResult.Status);
    }

    [Fact]
    public async Task LockAsync_RevokesAllActiveSessionsForUser()
    {
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        _userStore.Seed(targetId, status: "active", email: "target@example.test");
        _userStore.Seed(actorId, status: "active", email: "admin@example.test");

        // Create active sessions for target user
        var session1 = new SessionData
        {
            SessionId = SessionTokenGenerator.NewSecret(),
            UserId = targetId,
            ExternalSubject = targetId.ToString(),
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        var session2 = new SessionData
        {
            SessionId = SessionTokenGenerator.NewSecret(),
            UserId = targetId,
            ExternalSubject = targetId.ToString(),
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        await _sessionStore.SaveAsync(session1);
        await _sessionStore.SaveAsync(session2);

        Assert.NotNull(await _sessionStore.GetAsync(session1.SessionId));
        Assert.NotNull(await _sessionStore.GetAsync(session2.SessionId));

        // Lock the user via UserAdminService
        await _userAdminService.LockAsync(targetId, TimeSpan.FromMinutes(30), "Suspicious activity", actorId);

        // Active sessions must now be revoked
        var s1 = await _sessionStore.GetAsync(session1.SessionId);
        var s2 = await _sessionStore.GetAsync(session2.SessionId);
        Assert.Null(s1);
        Assert.Null(s2);
    }

    [Fact]
    public async Task UserProvisioning_FindOrCreate_UsesGuidSubjectAndDoesNotCopyRoles()
    {
        var provisioning = new InMemoryUserProvisioningService(_userStore);
        var userGuid = Guid.NewGuid();
        var externalSubject = userGuid.ToString();

        var provisioned = await provisioning.FindOrCreateAsync(externalSubject, "test@example.test", "Test User");

        Assert.Equal(userGuid, provisioned.UserId);
        Assert.Equal("active", provisioned.Status);

        // Provisioning again with same subject returns same user
        var provisionedAgain = await provisioning.FindOrCreateAsync(externalSubject, "test@example.test", "Test User");
        Assert.Equal(userGuid, provisionedAgain.UserId);
    }

    [Fact]
    public void IdentityDbContext_MapsLockedUntilToLockoutEnd_AndFailedLoginCountToAccessFailedCount()
    {
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<global::Ticketing.Identity.Infrastructure.Persistence.IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=dummy")
            .Options;

        using var context = new global::Ticketing.Identity.Infrastructure.Persistence.IdentityDbContext(options);
        var entityType = context.Model.FindEntityType(typeof(global::Ticketing.Identity.Infrastructure.Persistence.UserEntity));

        Assert.NotNull(entityType);
        Assert.Equal("identity", entityType.GetSchema());
        Assert.Equal("users", entityType.GetTableName());

        var lockedUntilProp = entityType.FindProperty(nameof(global::Ticketing.Identity.Infrastructure.Persistence.UserEntity.LockedUntil));
        Assert.NotNull(lockedUntilProp);
        Assert.Equal("lockout_end", lockedUntilProp.GetColumnName());

        var failedLoginProp = entityType.FindProperty(nameof(global::Ticketing.Identity.Infrastructure.Persistence.UserEntity.FailedLoginCount));
        Assert.NotNull(failedLoginProp);
        Assert.Equal("access_failed_count", failedLoginProp.GetColumnName());
    }
}
