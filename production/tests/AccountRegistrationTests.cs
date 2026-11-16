using System.Reflection;
using Microsoft.AspNetCore.Http;
using Ticketing.Core.Resources;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class AccountRegistrationTests
{
    [Fact]
    public async Task Register_CreatesPendingUserCustomerRoleAndConfirmationOutbox()
    {
        var ctx = await TestContext.CreateAsync();

        var result = await ctx.Accounts.RegisterAsync(new RegisterAccountRequest(
            "Alice@Example.COM",
            "P@ssw0rd!",
            "Alice",
            "terms-2026-09"));

        Assert.Equal(StatusCodes.Status202Accepted, result.Status);
        Assert.Equal(BusinessErrorCodes.AccountActionAccepted, result.Code);
        var user = Assert.Single(ctx.Users.Users.Values);
        Assert.Equal("pending", user.Status);
        Assert.Equal("alice@example.com", user.Email);
        Assert.Single(ctx.Rbac.UserRolesByUser[user.Id].Values);
        Assert.Single(ctx.Accounts.Outbox);
    }

    [Fact]
    public async Task Register_DuplicateCaseVariantIsNeutralAndDoesNotCreateSecondUser()
    {
        var ctx = await TestContext.CreateAsync();

        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("bob@example.com", "P@ssw0rd!", null, "terms"));
        var duplicate = await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("BOB@example.com", "P@ssw0rd!", null, "terms"));

        Assert.Equal(StatusCodes.Status202Accepted, duplicate.Status);
        Assert.Single(ctx.Users.Users.Values);
        Assert.Single(ctx.Accounts.Outbox);
    }

    [Fact]
    public async Task Register_ConcurrentDuplicateCreatesOneAccount()
    {
        var ctx = await TestContext.CreateAsync();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            ctx.Accounts.RegisterAsync(new RegisterAccountRequest("race@example.com", "P@ssw0rd!", null, "terms"))));

        Assert.Single(ctx.Users.Users.Values);
        Assert.Single(ctx.Accounts.Outbox);
    }

    [Fact]
    public async Task ConfirmEmail_IsSingleUse()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("c@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        var token = ReadToken(ctx.Accounts.Outbox, "email_confirmation");

        var ok = await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, token));
        var replay = await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, token));

        Assert.Equal(StatusCodes.Status200OK, ok.Status);
        Assert.Equal("active", ctx.Users.Get(user.Id)!.Status);
        Assert.Equal(StatusCodes.Status400BadRequest, replay.Status);
        Assert.Equal(BusinessErrorCodes.AccountConfirmationInvalid, replay.Code);
    }

    [Fact]
    public async Task ConfirmEmail_RejectsExpiredToken()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("d@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        var expired = ctx.Accounts.IssueExpiredToken(user.Id);

        var result = await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, expired));

        Assert.Equal(StatusCodes.Status400BadRequest, result.Status);
        Assert.Equal("pending", ctx.Users.Get(user.Id)!.Status);
    }

    [Fact]
    public async Task ResendConfirmation_IsNeutralForUnknownEmail()
    {
        var ctx = await TestContext.CreateAsync();

        var result = await ctx.Accounts.ResendConfirmationAsync(new ResendConfirmationRequest("missing@example.com"));

        Assert.Equal(StatusCodes.Status202Accepted, result.Status);
        Assert.Empty(ctx.Accounts.Outbox);
    }

    [Fact]
    public async Task ForgotPassword_IsNeutralAndEnqueuesOnlyForActiveAccount()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("e@example.com", "P@ssw0rd!", null, "terms"));

        var pending = await ctx.Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("e@example.com"));
        var unknown = await ctx.Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("missing@example.com"));

        Assert.Equal(StatusCodes.Status202Accepted, pending.Status);
        Assert.Equal(StatusCodes.Status202Accepted, unknown.Status);
        Assert.DoesNotContain(ctx.Accounts.Outbox, e => ReadPurpose(e) == "password_reset");

        var user = Assert.Single(ctx.Users.Users.Values);
        await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "email_confirmation")));
        await ctx.Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("E@example.com"));

        Assert.Contains(ctx.Accounts.Outbox, e => ReadPurpose(e) == "password_reset");
    }

    [Fact]
    public async Task ResetPassword_IsSingleUseAndRevokesSessions()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("f@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "email_confirmation")));
        await ctx.Sessions.SaveAsync(new SessionData
        {
            SessionId = "session-1",
            UserId = user.Id,
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        await ctx.Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("f@example.com"));
        var token = ReadToken(ctx.Accounts.Outbox, "password_reset");

        var ok = await ctx.Accounts.ResetPasswordAsync(new ResetPasswordRequest(user.Id, token, "N3wpass!"));
        var replay = await ctx.Accounts.ResetPasswordAsync(new ResetPasswordRequest(user.Id, token, "N3wpass!"));

        Assert.Equal(StatusCodes.Status200OK, ok.Status);
        Assert.Equal(BusinessErrorCodes.PasswordResetInvalid, replay.Code);
        Assert.Null(await ctx.Sessions.GetAsync("session-1"));
        Assert.Contains(ctx.Audit.Entries, e => e.Action == "password.reset" && e.MetadataJson is null);
    }

    [Fact]
    public async Task ResetPassword_RejectsExpiredTokenAndWeakPassword()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("g@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        var expired = ctx.Accounts.IssueExpiredResetToken(user.Id);

        var expiredResult = await ctx.Accounts.ResetPasswordAsync(new ResetPasswordRequest(user.Id, expired, "N3wpass!"));
        await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "email_confirmation")));
        await ctx.Accounts.ForgotPasswordAsync(new ForgotPasswordRequest("g@example.com"));
        var weak = await ctx.Accounts.ResetPasswordAsync(new ResetPasswordRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "password_reset"), "weak"));

        Assert.Equal(BusinessErrorCodes.PasswordResetInvalid, expiredResult.Code);
        Assert.Equal(BusinessErrorCodes.ValidationError, weak.Code);
    }

    [Fact]
    public async Task ChangePassword_RequiresCurrentPasswordAndRevokesSessions()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("h@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        await ctx.Sessions.SaveAsync(new SessionData
        {
            SessionId = "session-2",
            UserId = user.Id,
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });

        var wrong = await ctx.Accounts.ChangePasswordAsync(user.Id, new ChangePasswordRequest(user.Id, "bad", "N3wpass!"));
        var ok = await ctx.Accounts.ChangePasswordAsync(user.Id, new ChangePasswordRequest(user.Id, "P@ssw0rd!", "N3wpass!"));

        Assert.Equal(BusinessErrorCodes.ValidationError, wrong.Code);
        Assert.Equal(StatusCodes.Status200OK, ok.Status);
        Assert.Null(await ctx.Sessions.GetAsync("session-2"));
        Assert.Contains(ctx.Audit.Entries, e => e.Action == "password.change" && e.MetadataJson is null);
    }

    [Fact]
    public async Task Login_RequiresConfirmedActiveAccountAndCorrectPassword()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("login@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);

        var pending = await ctx.Accounts.LoginAsync(new LoginAccountRequest("login@example.com", "P@ssw0rd!", "/connect/authorize"));
        await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "email_confirmation")));
        var wrong = await ctx.Accounts.LoginAsync(new LoginAccountRequest("login@example.com", "bad", "/connect/authorize"));
        var ok = await ctx.Accounts.LoginAsync(new LoginAccountRequest("LOGIN@example.com", "P@ssw0rd!", "/connect/authorize"));

        Assert.Equal(BusinessErrorCodes.LoginFailed, pending.Code);
        Assert.Equal(BusinessErrorCodes.LoginFailed, wrong.Code);
        Assert.Equal(StatusCodes.Status200OK, ok.Status);
        Assert.Equal(user.Id, ok.UserId);
    }

    [Fact]
    public async Task MfaSetupConfirmAndLoginChallenge_IsSingleUse()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("mfa@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "email_confirmation")));

        var setup = await ctx.Accounts.SetupMfaAsync(user.Id);
        var wrongConfirm = await ctx.Accounts.ConfirmMfaAsync(user.Id, "000000");
        var confirm = await ctx.Accounts.ConfirmMfaAsync(user.Id, ctx.Accounts.CurrentMfaCode(user.Id));

        Assert.Equal(StatusCodes.Status200OK, setup.Status);
        Assert.StartsWith("otpauth://totp/", setup.AuthenticatorUri);
        Assert.Equal(BusinessErrorCodes.ValidationError, wrongConfirm.Code);
        Assert.Equal(StatusCodes.Status200OK, confirm.Status);
        Assert.Equal(10, confirm.RecoveryCodes!.Count);

        var pending = await ctx.Accounts.LoginAsync(new LoginAccountRequest("mfa@example.com", "P@ssw0rd!", "/connect/authorize"));
        Assert.True(pending.RequiresMfa);
        Assert.Null(pending.UserId);

        var bad = await ctx.Accounts.VerifyLoginMfaAsync(new VerifyLoginMfaRequest(pending.MfaChallengeId!, "111111"));
        var replay = await ctx.Accounts.VerifyLoginMfaAsync(new VerifyLoginMfaRequest(pending.MfaChallengeId!, ctx.Accounts.CurrentMfaCode(user.Id)));

        Assert.Equal(BusinessErrorCodes.LoginFailed, bad.Code);
        Assert.Equal(BusinessErrorCodes.LoginFailed, replay.Code);

        pending = await ctx.Accounts.LoginAsync(new LoginAccountRequest("mfa@example.com", "P@ssw0rd!", "/connect/authorize"));
        var ok = await ctx.Accounts.VerifyLoginMfaAsync(new VerifyLoginMfaRequest(pending.MfaChallengeId!, ctx.Accounts.CurrentMfaCode(user.Id)));

        Assert.Equal(StatusCodes.Status200OK, ok.Status);
        Assert.Equal(user.Id, ok.UserId);
    }

    [Fact]
    public async Task RecoveryCodes_AreOneTime_AndManagementRequiresStrongAuth()
    {
        var ctx = await TestContext.CreateAsync();
        await ctx.Accounts.RegisterAsync(new RegisterAccountRequest("recovery@example.com", "P@ssw0rd!", null, "terms"));
        var user = Assert.Single(ctx.Users.Users.Values);
        await ctx.Accounts.ConfirmEmailAsync(new ConfirmEmailRequest(user.Id, ReadToken(ctx.Accounts.Outbox, "email_confirmation")));
        await ctx.Accounts.SetupMfaAsync(user.Id);
        var confirm = await ctx.Accounts.ConfirmMfaAsync(user.Id, ctx.Accounts.CurrentMfaCode(user.Id));
        var recoveryCode = confirm.RecoveryCodes!.First();

        var deniedDisable = await ctx.Accounts.DisableMfaAsync(user.Id, recentStrongAuth: false);
        var deniedRegenerate = await ctx.Accounts.RegenerateRecoveryCodesAsync(user.Id, recentStrongAuth: false);

        Assert.Equal(StatusCodes.Status403Forbidden, deniedDisable.Status);
        Assert.Equal(StatusCodes.Status403Forbidden, deniedRegenerate.Status);

        var pending = await ctx.Accounts.LoginAsync(new LoginAccountRequest("recovery@example.com", "P@ssw0rd!", "/"));
        var ok = await ctx.Accounts.VerifyLoginMfaAsync(new VerifyLoginMfaRequest(pending.MfaChallengeId!, recoveryCode));
        pending = await ctx.Accounts.LoginAsync(new LoginAccountRequest("recovery@example.com", "P@ssw0rd!", "/"));
        var reused = await ctx.Accounts.VerifyLoginMfaAsync(new VerifyLoginMfaRequest(pending.MfaChallengeId!, recoveryCode));

        Assert.Equal(StatusCodes.Status200OK, ok.Status);
        Assert.Equal(BusinessErrorCodes.LoginFailed, reused.Code);

        var regenerated = await ctx.Accounts.RegenerateRecoveryCodesAsync(user.Id, recentStrongAuth: true);
        var disabled = await ctx.Accounts.DisableMfaAsync(user.Id, recentStrongAuth: true);

        Assert.Equal(10, regenerated.RecoveryCodes!.Count);
        Assert.Equal(StatusCodes.Status200OK, disabled.Status);
    }

    private static string ReadToken(IEnumerable<object> outbox, string purpose) =>
        ReadProperty(outbox.Single(e => ReadPurpose(e) == purpose), "token");

    private static string ReadPurpose(object outboxEvent) =>
        ReadProperty(outboxEvent, "purpose");

    private static string ReadProperty(object outboxEvent, string name) =>
        (string)outboxEvent.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)!.GetValue(outboxEvent)!;

    private sealed record TestContext(
        InMemoryAccountService Accounts,
        InMemoryUserStore Users,
        InMemoryRbacStore Rbac,
        InMemorySessionStore Sessions,
        InMemoryAuditLogService Audit)
    {
        public static async Task<TestContext> CreateAsync()
        {
            var rbac = new InMemoryRbacStore();
            var users = new InMemoryUserStore(rbac);
            var sessions = new InMemorySessionStore();
            var audit = new InMemoryAuditLogService();
            var roles = new InMemoryRoleService(rbac);
            var userRoles = new InMemoryUserRoleService(rbac);
            await roles.CreateAsync(new CreateRoleRequest("customer", null, "global"));
            return new TestContext(new InMemoryAccountService(users, rbac, userRoles, sessions, audit), users, rbac, sessions, audit);
        }
    }
}
