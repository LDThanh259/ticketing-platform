using Ticketing.Identity.Infrastructure;
using Xunit;

public class UserStatusServiceTests
{
    [Fact]
    public async Task ActiveUser_IsAllowed()
    {
        var svc = new InMemoryUserStatusService();
        var result = await svc.CheckAccessAsync(Guid.NewGuid());
        Assert.False(result.IsBlocked);
        Assert.Equal("active", result.Status);
    }

    [Fact]
    public async Task BannedUser_IsBlocked()
    {
        var svc = new InMemoryUserStatusService();
        var userId = Guid.NewGuid();
        svc.Seed(userId, "banned");

        var result = await svc.CheckAccessAsync(userId);

        Assert.True(result.IsBlocked);
        Assert.Equal("banned", result.Status);
    }

    [Fact]
    public async Task DisabledUser_IsBlocked()
    {
        var svc = new InMemoryUserStatusService();
        var userId = Guid.NewGuid();
        svc.Seed(userId, "disabled");

        var result = await svc.CheckAccessAsync(userId);

        Assert.True(result.IsBlocked);
    }

    [Fact]
    public async Task LockedUser_WithActiveLock_IsBlocked()
    {
        var svc = new InMemoryUserStatusService();
        var userId = Guid.NewGuid();
        svc.Seed(userId, "locked", DateTime.UtcNow.AddMinutes(15));

        var result = await svc.CheckAccessAsync(userId);

        Assert.True(result.IsBlocked);
        Assert.NotNull(result.LockedUntil);
    }

    [Fact]
    public async Task LockedUser_WithExpiredLock_IsAllowed_AndLockFieldsReset()
    {
        var svc = new InMemoryUserStatusService();
        var userId = Guid.NewGuid();
        svc.Seed(userId, "locked", DateTime.UtcNow.AddMinutes(-5));

        var result = await svc.CheckAccessAsync(userId);

        Assert.False(result.IsBlocked);
        Assert.Equal("active", result.Status);
        Assert.Null(result.LockedUntil);

        var row = svc.Get(userId);
        Assert.NotNull(row);
        Assert.Equal("active", row.Status);
        Assert.Null(row.LockedUntil);
    }

    [Fact]
    public async Task RecordSuccessfulLogin_SetsLastLoginAt()
    {
        var svc = new InMemoryUserStatusService();
        var userId = Guid.NewGuid();
        svc.Seed(userId, "locked", DateTime.UtcNow.AddMinutes(-1));

        await svc.CheckAccessAsync(userId);
        await svc.RecordSuccessfulLoginAsync(userId);

        var row = svc.Get(userId);
        Assert.NotNull(row);
        Assert.Equal("active", row.Status);
        Assert.NotNull(row.LastLoginAt);
    }
}