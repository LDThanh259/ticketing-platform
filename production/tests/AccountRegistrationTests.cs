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
        var token = ReadToken(Assert.Single(ctx.Accounts.Outbox));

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

    private static string ReadToken(object outboxEvent) =>
        (string)outboxEvent.GetType().GetProperty("token", BindingFlags.Instance | BindingFlags.Public)!.GetValue(outboxEvent)!;

    private sealed record TestContext(
        InMemoryAccountService Accounts,
        InMemoryUserStore Users,
        InMemoryRbacStore Rbac)
    {
        public static async Task<TestContext> CreateAsync()
        {
            var rbac = new InMemoryRbacStore();
            var users = new InMemoryUserStore(rbac);
            var roles = new InMemoryRoleService(rbac);
            var userRoles = new InMemoryUserRoleService(rbac);
            await roles.CreateAsync(new CreateRoleRequest("customer", null, "global"));
            return new TestContext(new InMemoryAccountService(users, rbac, userRoles), users, rbac);
        }
    }
}
