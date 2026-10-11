using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class SessionServiceLifecycleTests
{
    [Fact]
    public async Task ExchangeCodeForSession_BannedUser_ThrowsForbidden_AndRevokesAllSessions()
    {
        var userId = Guid.NewGuid();
        var provisioning = new InMemoryUserProvisioningService();
        provisioning.Users["user1"] = userId;

        var status = new InMemoryUserStatusService();
        status.Seed(userId, "banned");

        var store = new InMemorySessionStore();
        var existingSecret = SessionTokenGenerator.NewSecret();
        await store.SaveAsync(new SessionData
        {
            SessionId = existingSecret,
            UserId = userId,
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });

        var svc = BuildSessionService(provisioning, status, store);

        var ex = await Assert.ThrowsAsync<ForbiddenException>(
            () => svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1"));

        Assert.Equal(BusinessErrorCodes.UserBlocked, ex.ErrorCode);
        Assert.Null(await store.GetAsync(existingSecret));
    }

    [Fact]
    public async Task ExchangeCodeForSession_LockedActiveUser_ThrowsForbidden()
    {
        var userId = Guid.NewGuid();
        var provisioning = new InMemoryUserProvisioningService();
        provisioning.Users["user1"] = userId;

        var status = new InMemoryUserStatusService();
        status.Seed(userId, "locked", DateTime.UtcNow.AddMinutes(10));

        var svc = BuildSessionService(provisioning, status);

        var ex = await Assert.ThrowsAsync<ForbiddenException>(
            () => svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1"));

        Assert.Equal(BusinessErrorCodes.UserLocked, ex.ErrorCode);
    }

    [Fact]
    public async Task ExchangeCodeForSession_LockedExpiredUser_LoginSucceeds_AndResetsLock()
    {
        var userId = Guid.NewGuid();
        var provisioning = new InMemoryUserProvisioningService();
        provisioning.Users["user1"] = userId;

        var status = new InMemoryUserStatusService();
        status.Seed(userId, "locked", DateTime.UtcNow.AddMinutes(-3));

        var svc = BuildSessionService(provisioning, status);

        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");

        Assert.False(string.IsNullOrEmpty(session.SessionId));
        var row = status.Get(userId);
        Assert.NotNull(row);
        Assert.Equal("active", row.Status);
        Assert.Null(row.LockedUntil);
        Assert.NotNull(row.LastLoginAt);
    }

    [Fact]
    public async Task RefreshSession_BannedUser_ReturnsNull_AndRevokesSessions()
    {
        var userId = Guid.NewGuid();
        var provisioning = new InMemoryUserProvisioningService();
        provisioning.Users["user1"] = userId;

        var status = new InMemoryUserStatusService();
        var store = new InMemorySessionStore();
        var svc = BuildSessionService(provisioning, status, store);

        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");
        status.Seed(userId, "banned");

        var refreshed = await svc.RefreshSessionAsync(session.SessionId);

        Assert.Null(refreshed);
        Assert.Null(await store.GetAsync(session.SessionId));
    }

    [Fact]
    public async Task RefreshSession_LockedExpiredUser_Refreshes_AndResetsLock()
    {
        var userId = Guid.NewGuid();
        var provisioning = new InMemoryUserProvisioningService();
        provisioning.Users["user1"] = userId;

        var status = new InMemoryUserStatusService();
        var store = new InMemorySessionStore();
        var svc = BuildSessionService(provisioning, status, store);

        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");
        status.Seed(userId, "locked", DateTime.UtcNow.AddMinutes(-1));

        var refreshed = await svc.RefreshSessionAsync(session.SessionId);

        Assert.NotNull(refreshed);
        var row = status.Get(userId);
        Assert.NotNull(row);
        Assert.Equal("active", row.Status);
        Assert.Null(row.LockedUntil);
    }

    [Fact]
    public async Task RefreshSession_GuestSession_IgnoresUserStatus()
    {
        var status = new InMemoryUserStatusService();
        var svc = BuildSessionService(statusService: status);

        var guest = await svc.CreateGuestSessionAsync();
        status.Seed(Guid.NewGuid(), "banned");

        var refreshed = await svc.RefreshSessionAsync(guest.SessionId);

        Assert.NotNull(refreshed);
        Assert.Equal("guest", refreshed.AuthStrength);
    }

    private static SessionService BuildSessionService(
        InMemoryUserProvisioningService? provisioning = null,
        InMemoryUserStatusService? statusService = null,
        InMemorySessionStore? store = null)
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => new FakeHandler(TokenResponse()))
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));
        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false });
        services.AddSingleton(new AuthServerOptions { Issuer = "http://localhost/", BffClientSecret = "bff-secret" });
        services.AddSingleton<ISessionStore>(store ?? new InMemorySessionStore());
        services.AddSingleton<IUserProvisioningService>(provisioning ?? new InMemoryUserProvisioningService());
        services.AddSingleton<IUserStatusService>(statusService ?? new InMemoryUserStatusService());
        services.AddSingleton<SessionService>();
        return services.BuildServiceProvider().GetRequiredService<SessionService>();
    }

    private static string TokenResponse() => JsonSerializer.Serialize(new
    {
        access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSJ9.signature",
        refresh_token = "refresh-123",
        id_token = BuildIdToken(),
        expires_in = 3600
    });

    private static string BuildIdToken()
    {
        var payload = JsonSerializer.Serialize(new { sub = "user1", preferred_username = "joe" });
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.{encoded}.signature";
    }
}
