using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class AccountMfaLockoutTests
{
    [Fact]
    public async Task WrongMfaAttemptsAcrossFreshChallengesAccumulateToAccountLockout()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateMfaUserAsync(users);
        var account = CreateAccount(services, users);
        const string wrongCode = "invalid-mfa-code";

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var login = await account.LoginAsync(new LoginAccountRequest(user.Email!, "P@ssw0rd!"));
            Assert.True(login.RequiresMfa);
            Assert.Equal(attempt - 1, await users.GetAccessFailedCountAsync(user));

            var verified = await account.VerifyLoginMfaAsync(
                new VerifyLoginMfaRequest(login.MfaChallengeId!, wrongCode));

            Assert.Equal(StatusCodes.Status401Unauthorized, verified.Status);
            Assert.Equal(attempt == 5 ? 0 : attempt, await users.GetAccessFailedCountAsync(user));
            Assert.Equal(attempt == 5, await users.IsLockedOutAsync(user));
        }
    }

    [Fact]
    public async Task SuccessfulMfaResetsAttemptsAfterChallenge()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateMfaUserAsync(users);
        var account = CreateAccount(services, users);
        const string wrongCode = "invalid-mfa-code";

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var login = await account.LoginAsync(new LoginAccountRequest(user.Email!, "P@ssw0rd!"));
            await account.VerifyLoginMfaAsync(new VerifyLoginMfaRequest(login.MfaChallengeId!, wrongCode));
        }

        Assert.Equal(3, await users.GetAccessFailedCountAsync(user));
        var loginWithMfa = await account.LoginAsync(new LoginAccountRequest(user.Email!, "P@ssw0rd!"));
        Assert.Equal(3, await users.GetAccessFailedCountAsync(user));
        var recoveryCodes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 5);

        var verified = await account.VerifyLoginMfaAsync(
            new VerifyLoginMfaRequest(loginWithMfa.MfaChallengeId!, recoveryCodes!.First()));

        Assert.Equal(StatusCodes.Status200OK, verified.Status);
        Assert.Equal(0, await users.GetAccessFailedCountAsync(user));
    }

    [Fact]
    public async Task PasswordOnlyLoginResetsAttemptsAfterSuccessfulPassword()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateMfaUserAsync(users, twoFactorEnabled: false);
        var account = CreateAccount(services, users);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await account.LoginAsync(new LoginAccountRequest(user.Email!, "wrong-password"));
        }

        Assert.Equal(3, await users.GetAccessFailedCountAsync(user));
        var login = await account.LoginAsync(new LoginAccountRequest(user.Email!, "P@ssw0rd!"));

        Assert.Equal(StatusCodes.Status200OK, login.Status);
        Assert.Equal(0, await users.GetAccessFailedCountAsync(user));
    }

    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<AuthDbContext>(options =>
            options.UseInMemoryDatabase(Guid.NewGuid().ToString("N")));
        services.AddIdentityCore<ApplicationUser>(options =>
        {
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
            .AddEntityFrameworkStores<AuthDbContext>()
            .AddDefaultTokenProviders();
        return services.BuildServiceProvider();
    }

    private static AccountService CreateAccount(IServiceProvider services, UserManager<ApplicationUser> users) =>
        new(
            users,
            services.GetRequiredService<AuthDbContext>(),
            new InMemorySessionStore(),
            new MfaChallengeStore(),
            new InMemoryAuditLogService(),
            new InMemoryOutboxRepository(),
            new MfaOptions());

    private static async Task<ApplicationUser> CreateMfaUserAsync(
        UserManager<ApplicationUser> users,
        bool twoFactorEnabled = true)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "mfa-lockout@example.test",
            Email = "mfa-lockout@example.test",
            EmailConfirmed = true,
            LockoutEnabled = true,
            TwoFactorEnabled = twoFactorEnabled
        };
        var created = await users.CreateAsync(user, "P@ssw0rd!");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        if (twoFactorEnabled)
            await users.ResetAuthenticatorKeyAsync(user);
        return user;
    }

}
