using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Api.DTOs;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OpenIddictClaimsMfaTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public OpenIddictClaimsMfaTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.UseInMemoryIdentity()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Identity:Mfa:Enabled", "true");
                builder.ConfigureServices(services =>
                {
                    services.AddHttpClient("oidc")
                        .ConfigurePrimaryHttpMessageHandler(sp =>
                            ((Microsoft.AspNetCore.TestHost.TestServer)sp.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()).CreateHandler());
                });
            });
    }

    [Fact]
    public async Task PipelineLogin_RequiresConsent_AndAllowsAdminDashboard()
    {
        var (_, cookie, userId) = await LoginAccountWithMfaAsync(_factory, "cli@example.test", "P@ssw0rd!");
        await SeedAdminPermissionAsync(_factory, userId, "catalog.events.read.admin");
        using var browser = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        const string callback = "http://127.0.0.1:48763/callback";
        var verifier = Pkce.CreateVerifier();
        var url = "/connect/authorize?client_id=ticketbox-pipeline&redirect_uri=" + Uri.EscapeDataString(callback)
            + "&response_type=code&scope=ticketing-api&state=cli&code_challenge="
            + Pkce.CreateChallenge(verifier) + "&code_challenge_method=S256";
        var anonymous = await browser.GetAsync(url);
        Assert.Contains("/auth?redirect=" + Uri.EscapeDataString(url), anonymous.Headers.Location!.ToString());
        browser.DefaultRequestHeaders.Add("Cookie", cookie);
        var html = await browser.GetStringAsync(url);
        var confirm = WebUtility.HtmlDecode(html.Split("href=\"")[1].Split('"')[0]);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync(confirm + "x")).StatusCode);
        var redirect = await browser.GetAsync(confirm);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        var query = System.Web.HttpUtility.ParseQueryString(redirect.Headers.Location!.Query);
        Assert.Equal("cli", query["state"]);
        using var cli = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var token = await cli.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string,string>
        {
            ["client_id"] = "ticketbox-pipeline", ["grant_type"] = "authorization_code",
            ["redirect_uri"] = callback, ["code_verifier"] = verifier, ["code"] = query["code"]!
        }));
        token.EnsureSuccessStatusCode();
        var data = await token.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(data.TryGetProperty("refresh_token", out _));
        cli.DefaultRequestHeaders.Authorization = new("Bearer", data.GetProperty("access_token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await cli.GetAsync("/api/catalog/imports/dashboard")).StatusCode);

        var services = _factory.Services;
        await services.GetRequiredService<IIdentitySeeder>().SeedAsync();
        var owner = SeedTargetUser(_factory);
        var org = await services.GetRequiredService<IOrganizationLifecycleService>().CreateAsync(
            new CreateOrganizationRequest("Test", "Test", "pipeline-test", owner), userId);
        var organizer = services.GetRequiredService<InMemoryRbacStore>().Roles.Values.Single(r => r.Name == "organizer");
        await services.GetRequiredService<IUserRoleService>().AssignAsync(owner, organizer.Id, org.Id, userId);
        const string context = "/api/catalog/imports/context";
        cli.DefaultRequestHeaders.Add("X-Organization-Id", org.Id.ToString());
        cli.DefaultRequestHeaders.Add("X-Ticketbox-Owner-Id", owner.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.GetAsync(context)).StatusCode);
        await SeedAdminPermissionAsync(_factory, userId, "catalog.ticketbox.import.admin");
        var response = await cli.GetAsync(context);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(owner.ToString(), await response.Content.ReadAsStringAsync());
        // Completed source registration must still allow the admin to read readiness
        // and configure an owned Draft after its map proposal is approved.
        Guid importedShow;
        Guid importedTicket;
        Guid foreignShow;
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var start = DateTime.UtcNow.AddDays(5);
            Event NewEvent(Guid organizer) =>
                Event.Create(
                    title: "Import", description: "", category: null,
                    mode: EventMode.Online, venueId: null,
                    bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null, deliveryMode: null,
                    refundPolicy: null, supportContactName: null, supportContactPhone: null,
                    seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
                    bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
                    organizerId: organizer, startAt: start, endAt: start.AddHours(2), organizationId: org.Id);
            var imported = NewEvent(owner);
            var show = imported.AddShow(start, start.AddHours(1));
            importedShow = show.Id;
            importedTicket = show.AddTicketType(null, "GA", 10m, 30, 1, 5, null, null,
                DateTime.UtcNow.AddDays(-1), start).Id;
            var foreign = NewEvent(userId);
            foreignShow = foreign.AddShow(start, start.AddHours(1)).Id;
            var empty = JsonSerializer.SerializeToElement(new { });
            var source = CatalogEventSource.Create(
                "ticketbox.vn", "456", imported.Id, org.Id, "test", new string('a', 64),
                null, empty, empty, empty, owner);
            source.MarkComplete();
            db.Events.AddRange(imported, foreign);
            db.EventSources.Add(source);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK,
            (await cli.GetAsync($"/api/catalog/shows/{importedShow}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cli.GetAsync($"/api/catalog/shows/{foreignShow}/preview")).StatusCode);
        using var publicClient = _factory.CreateClient();
        var csrfResponse = await publicClient.GetAsync("/api/catalog/categories");
        csrfResponse.EnsureSuccessStatusCode();
        var csrfCookie = csrfResponse.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN="));
        var csrfValue = Uri.UnescapeDataString(csrfCookie["XSRF-TOKEN=".Length..csrfCookie.IndexOf(';')]);
        cli.DefaultRequestHeaders.Add("Cookie", $"XSRF-TOKEN={csrfValue}");
        cli.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrfValue);
        var configuration = new SaveShowConfigurationRequest(
            1, Guid.NewGuid(), null,
            [new TicketAssignmentRequest(
                importedTicket, TicketSalesMode.GeneralAdmission, null, null)]);
        var savedConfiguration = await cli.PostAsJsonAsync(
            $"/api/catalog/shows/{importedShow}/configuration",
            configuration);
        Assert.True(savedConfiguration.IsSuccessStatusCode,
            await savedConfiguration.Content.ReadAsStringAsync());
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var imported = db.Events.Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
                .Single(e => e.Shows.Any(s => s.Id == importedShow));
            Assert.Equal(EventStatus.Draft, imported.Status);
            Assert.Equal(TicketSalesMode.GeneralAdmission, imported.Shows.Single().TicketTypes.Single().SalesMode);
            imported.SubmitForReview(autoApprove: false);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.PostAsJsonAsync(
            $"/api/catalog/shows/{importedShow}/configuration", configuration)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.PostAsJsonAsync(
            $"/api/catalog/shows/{foreignShow}/configuration",
            configuration)).StatusCode);
        var audit = Assert.IsType<InMemoryAuditLogService>(services.GetRequiredService<IAuditLogService>());
        Assert.Contains(audit.Entries, x => x.ActorUserId == userId && x.Action == "ticketbox.import.finish"
            && x.TargetId == org.Id.ToString("N") && x.MetadataJson!.Contains(owner.ToString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.GetAsync("/api/catalog/categories")).StatusCode);
        cli.DefaultRequestHeaders.Remove("X-Ticketbox-Owner-Id");
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.GetAsync(context)).StatusCode);
        cli.DefaultRequestHeaders.Add("X-Ticketbox-Owner-Id", Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.GetAsync(context)).StatusCode);
    }

    [Fact]
    public async Task MfaLogin_FlowTo_OpenIddict_And_BffSession_AllowsAdminEndpoint()
    {
        var factory = _factory;
        var (client, authCookie, userId) = await LoginAccountWithMfaAsync(factory, "mfa-admin@example.test", "P@ssw0rd!");
        await SeedAdminPermissionAsync(factory, userId, "identity.users.read.global");
        SeedTargetUser(factory);

        // 1. Authorize via OpenIddict with ticketing_auth cookie
        var (code, codeVerifier) = await GetOpenIddictAuthCodeAsync(factory, authCookie);

        // 2. Exchange authorization code for BFF session
        var sessionService = factory.Services.GetRequiredService<SessionService>();
        var callbackUri = "http://localhost:3000/auth/callback";
        var session = await sessionService.ExchangeCodeForSessionAsync(code, callbackUri, codeVerifier);

        Assert.NotNull(session.IdToken);
        using var idTokenDoc = JsonDocument.Parse(ReadJwtPayload(session.IdToken!));
        var idToken = idTokenDoc.RootElement;
        Assert.Equal(userId.ToString(), idToken.GetProperty("internal_user_id").GetString());
        Assert.Equal("phr", idToken.GetProperty("acr").GetString());
        Assert.Equal("mfa", idToken.GetProperty("auth_strength").GetString());
        Assert.Contains("otp", idToken.GetProperty("amr").EnumerateArray().Select(x => x.GetString()));

        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={session.SessionId}");

        // 3. Verify /api/v1/session payload contains MFA proof
        var sessionRes = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, sessionRes.StatusCode);
        using var sessionDoc = JsonDocument.Parse(await sessionRes.Content.ReadAsStringAsync());
        var data = sessionDoc.RootElement.GetProperty("data");

        Assert.True(data.GetProperty("authenticated").GetBoolean());
        Assert.Equal("oidc", data.GetProperty("authStrength").GetString());
        Assert.True(data.GetProperty("isMfa").GetBoolean());
        Assert.Equal("phr", data.GetProperty("acr").GetString());

        var amrList = data.GetProperty("amr").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Contains("pwd", amrList);
        Assert.Contains("otp", amrList);

        // 4. Verify privileged admin endpoint access works (200 OK)
        var adminRes = await client.GetAsync("/api/v1/identity/users");
        Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
    }

    [Fact]
    public async Task PasswordOnlyLogin_FlowTo_OpenIddict_And_BffSession_Returns403()
    {
        var factory = _factory;
        var (client, authCookie, userId) = await LoginAccountPasswordOnlyAsync(factory, "pwd-only@example.test", "P@ssw0rd!");
        await SeedAdminPermissionAsync(factory, userId, "identity.users.read.global");

        // 1. Authorize via OpenIddict with ticketing_auth cookie
        var (code, codeVerifier) = await GetOpenIddictAuthCodeAsync(factory, authCookie);

        // 2. Exchange authorization code for BFF session
        var sessionService = factory.Services.GetRequiredService<SessionService>();
        var callbackUri = "http://localhost:3000/auth/callback";
        var session = await sessionService.ExchangeCodeForSessionAsync(code, callbackUri, codeVerifier);

        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={session.SessionId}");

        // 3. Verify /api/v1/session payload reflects non-MFA state
        var sessionRes = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, sessionRes.StatusCode);
        using var sessionDoc = JsonDocument.Parse(await sessionRes.Content.ReadAsStringAsync());
        var data = sessionDoc.RootElement.GetProperty("data");

        Assert.True(data.GetProperty("authenticated").GetBoolean());
        Assert.False(data.GetProperty("isMfa").GetBoolean());

        // 4. Privileged admin endpoint access must be denied (403 Forbidden)
        var adminRes = await client.GetAsync("/api/v1/identity/users");
        Assert.Equal(HttpStatusCode.Forbidden, adminRes.StatusCode);
    }

    [Fact]
    public async Task PasswordChange_RevokesOldTicketingAuthCookie()
    {
        var (_, authCookie, userId) = await LoginAccountPasswordOnlyAsync(
            _factory, "cookie-revoke@example.test", "P@ssw0rd!");
        var accounts = _factory.Services.GetRequiredService<IAccountService>();

        var changed = await accounts.ChangePasswordAsync(
            userId,
            new ChangePasswordRequest(userId, "P@ssw0rd!", "NewP@ssw0rd1!"));
        Assert.Equal(HttpStatusCode.OK, (HttpStatusCode)changed.Status);

        using var authorizeClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        authorizeClient.DefaultRequestHeaders.Add("Cookie", authCookie);
        var verifier = Pkce.CreateVerifier();
        var authorizeUrl = "/connect/authorize?client_id=ticketing-bff"
            + "&redirect_uri=" + Uri.EscapeDataString("http://localhost:3000/auth/callback")
            + "&response_type=code&scope=openid%20profile%20email%20ticketing-api&state=stale-cookie"
            + "&code_challenge=" + Pkce.CreateChallenge(verifier)
            + "&code_challenge_method=S256";

        using var response = await authorizeClient.GetAsync(authorizeUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/auth", response.Headers.Location?.AbsolutePath);
        Assert.DoesNotContain("code=", response.Headers.Location?.Query ?? string.Empty);
    }

    [Fact]
    public async Task LogoutAndReloginWithMfa_RestoresAdminAccess()
    {
        var factory = _factory;
        var email = "relogin-admin@example.test";
        var (client, authCookie, userId) = await LoginAccountWithMfaAsync(factory, email, "P@ssw0rd!");
        await SeedAdminPermissionAsync(factory, userId, "identity.users.read.global");
        SeedTargetUser(factory);

        var (code, codeVerifier) = await GetOpenIddictAuthCodeAsync(factory, authCookie);

        var sessionService = factory.Services.GetRequiredService<SessionService>();
        var callbackUri = "http://localhost:3000/auth/callback";
        var session = await sessionService.ExchangeCodeForSessionAsync(code, callbackUri, codeVerifier);

        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={session.SessionId}");

        // Logout session
        var logoutRes = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.OK, logoutRes.StatusCode);

        // Re-login with MFA
        var (client2, authCookie2, userId2) = await LoginAccountWithMfaAsync(factory, email, "P@ssw0rd!");
        var (code2, codeVerifier2) = await GetOpenIddictAuthCodeAsync(factory, authCookie2);
        var session2 = await sessionService.ExchangeCodeForSessionAsync(code2, callbackUri, codeVerifier2);

        client2.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={session2.SessionId}");

        var adminRes = await client2.GetAsync("/api/v1/identity/users");
        Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
    }

    private static async Task<(HttpClient Client, string AuthCookie, Guid UserId)> LoginAccountWithMfaAsync(
        WebApplicationFactory<Program> factory, string email, string password)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var accounts = (InMemoryAccountService)factory.Services.GetRequiredService<IAccountService>();

        await accounts.RegisterAsync(new(email, password, "MFA Admin", "terms"));
        var users = factory.Services.GetRequiredService<InMemoryUserStore>();
        var user = users.Users.Values.Single(u => u.Email == email);
        var confirmation = JsonSerializer.SerializeToElement(accounts.Outbox.Last());
        await accounts.ConfirmEmailAsync(new(user.Id, confirmation.GetProperty("token").GetString()!));
        await accounts.SetupMfaAsync(user.Id);
        await accounts.ConfirmMfaAsync(user.Id, accounts.CurrentMfaCode(user.Id));

        var csrfRes = await client.GetAsync("/api/v1/session");
        var xsrfCookie = csrfRes.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN="));
        var csrf = Uri.UnescapeDataString(xsrfCookie["XSRF-TOKEN=".Length..xsrfCookie.IndexOf(';')]);
        client.DefaultRequestHeaders.Add("Cookie", $"XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);

        using var loginRes = await client.PostAsJsonAsync("/api/v1/account/login", new { email, password, continueUrl = "/" });
        var challengeDoc = JsonDocument.Parse(await loginRes.Content.ReadAsStringAsync());
        var challengeId = challengeDoc.RootElement.GetProperty("data").GetProperty("challengeId").GetString()!;

        using var verifiedRes = await client.PostAsJsonAsync("/api/v1/account/login/mfa", new { challengeId, code = accounts.CurrentMfaCode(user.Id) });
        Assert.Equal(HttpStatusCode.OK, verifiedRes.StatusCode);

        var authCookieHeader = verifiedRes.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ticketing_auth="));
        var authCookie = authCookieHeader.Split(';')[0];
        return (client, authCookie, user.Id);
    }

    private static async Task<(HttpClient Client, string AuthCookie, Guid UserId)> LoginAccountPasswordOnlyAsync(
        WebApplicationFactory<Program> factory, string email, string password)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var accounts = (InMemoryAccountService)factory.Services.GetRequiredService<IAccountService>();

        await accounts.RegisterAsync(new(email, password, "Password Admin", "terms"));
        var users = factory.Services.GetRequiredService<InMemoryUserStore>();
        var user = users.Users.Values.Single(u => u.Email == email);
        var confirmation = JsonSerializer.SerializeToElement(accounts.Outbox.Last());
        await accounts.ConfirmEmailAsync(new(user.Id, confirmation.GetProperty("token").GetString()!));

        var csrfRes = await client.GetAsync("/api/v1/session");
        var xsrfCookie = csrfRes.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN="));
        var csrf = Uri.UnescapeDataString(xsrfCookie["XSRF-TOKEN=".Length..xsrfCookie.IndexOf(';')]);
        client.DefaultRequestHeaders.Add("Cookie", $"XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);

        using var loginRes = await client.PostAsJsonAsync("/api/v1/account/login", new { email, password, continueUrl = "/" });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);

        var authCookieHeader = loginRes.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ticketing_auth="));
        var authCookie = authCookieHeader.Split(';')[0];
        return (client, authCookie, user.Id);
    }

    private static async Task<(string Code, string CodeVerifier)> GetOpenIddictAuthCodeAsync(
        WebApplicationFactory<Program> factory, string authCookie)
    {
        var verifier = Pkce.CreateVerifier();
        var challenge = Pkce.CreateChallenge(verifier);
        var state = Guid.NewGuid().ToString("n");

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("Cookie", authCookie);

        var authorizeUrl = $"/connect/authorize?client_id=ticketing-bff&redirect_uri={Uri.EscapeDataString("http://localhost:3000/auth/callback")}&response_type=code&scope=openid%20profile%20email%20ticketing-api&state={state}&code_challenge={challenge}&code_challenge_method=S256";

        var res = await client.GetAsync(authorizeUrl);
        Assert.True(res.StatusCode == HttpStatusCode.Redirect,
            $"Authorize failed: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");

        var location = res.Headers.Location!;
        var query = System.Web.HttpUtility.ParseQueryString(location.Query);
        var code = query["code"]!;
        Assert.NotNull(code);

        return (code, verifier);
    }

    private static async Task SeedAdminPermissionAsync(WebApplicationFactory<Program> factory, Guid userId, string permissionKey)
    {
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        var role = await roles.CreateAsync(new CreateRoleRequest($"global-admin-{Guid.NewGuid():N}", null, "global", IsSystem: false));
        var perm = await permissions.GetByKeyAsync(permissionKey)
            ?? await permissions.CreateAsync(new CreatePermissionRequest(permissionKey, "identity", "global"));
        await roles.AddPermissionAsync(role.Id, perm.Id);
        await userRoles.AssignAsync(userId, role.Id, null, null);
    }

    private static Guid SeedTargetUser(WebApplicationFactory<Program> factory)
    {
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var id = Guid.NewGuid();
        userStore.Seed(id, "active", externalSubject: id.ToString("N"));
        return id;
    }

    private static string ReadJwtPayload(string token)
    {
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload));
    }
}
