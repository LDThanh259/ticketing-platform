using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Identity;
using Ticketing.Identity.Domain;
using Ticketing.Identity.Infrastructure;
using Xunit;

/// <summary>
/// IDENTITY-042 — MFA bắt buộc cho vai trò đặc quyền.
/// Bằng chứng âm tính bắt buộc: tài khoản có role/quyền đặc quyền nhưng phiên
/// KHÔNG có bằng chứng MFA (acr/amr) phải bị TỪ CHỐI 403 trên endpoint đặc quyền;
/// tài khoản thường không bị ảnh hưởng ở endpoint thường. Client không thể tự gán
/// acr/amr/roles (bearer JWT tự ký bị 401; session cookie là secret opaque).
/// </summary>
public class MfaPrivilegedPolicyTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly string ExternalSubject = "11111111-1111-1111-1111-111111111111";

    private readonly WebApplicationFactory<Program> _factory;

    public MfaPrivilegedPolicyTests(WebApplicationFactory<Program> factory)
    {
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory;
    }

    [Fact]
    public async Task Unauthenticated_AdminEndpoint_Returns401()
    {
        var factory = IsolatedFactory();
        var client = factory.CreateClient();

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    /// <summary>Bằng chứng âm tính lõi: admin có quyền, KHÔNG MFA → 403 problem+json.</summary>
    [Fact]
    public async Task PrivilegedActor_WithoutMfa_IsDenied_403_ProblemJson()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, ActorId); // roles customer, không acr/amr
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/users");

        using var doc = await ProblemDetailsAssert.ReadAsync(res, HttpStatusCode.Forbidden);
        // code 1003 = Forbidden (chuẩn ApiProblem), không lộ chi tiết nội bộ.
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.Forbidden, doc.RootElement.GetProperty("code").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("detail", out _) == false);
    }

    /// <summary>Admin role (claim roles=admin) nhưng phiên không MFA → vẫn bị chặn 403.</summary>
    [Fact]
    public async Task AdminRoleClaim_WithoutMfa_IsDenied_403()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateSessionWithIdTokenAsync(
            factory, ActorId, new Dictionary<string, object?>
            {
                ["sub"] = ExternalSubject,
                ["preferred_username"] = "joe",
                ["roles"] = new[] { "admin" }
            });
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task PrivilegedActor_WithAcrPhr_Allowed_200()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");
        SeedTargetUser(factory);

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId, roles: ["admin"]);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    /// <summary>MFA qua amr (otp) mà không có acr vẫn được coi là verified (any-of mapping).</summary>
    [Fact]
    public async Task PrivilegedActor_WithAmrOtp_Allowed_200()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");
        SeedTargetUser(factory);

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(
            factory, ActorId, roles: ["admin"], acr: null, amr: ["otp", "pwd"]);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    /// <summary>amr chỉ có password + acr ngoài danh sách → KHÔNG strong → 403.</summary>
    [Fact]
    public async Task PrivilegedActor_WithPasswordOnlyEvidence_IsDenied_403()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateSessionWithIdTokenAsync(
            factory, ActorId, new Dictionary<string, object?>
            {
                ["sub"] = ExternalSubject,
                ["preferred_username"] = "joe",
                ["roles"] = new[] { "admin" },
                ["acr"] = "1",               // mức xác thực thường, KHÔNG trong VerifiedAcrValues
                ["amr"] = new[] { "pwd" }    // password đơn — KHÔNG phải MFA
            });
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    /// <summary>Bật tắt feature (Identity:Mfa:Enabled=false) = fail-open để rollback/dev.</summary>
    [Fact]
    public async Task MfaDisabled_PrivilegedActor_WithoutMfa_Allowed_200()
    {
        var factory = IsolatedFactory();
        factory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:Mfa:Enabled", "false"));
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");
        SeedTargetUser(factory);

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, ActorId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    /// <summary>Fail-open chỉ bỏ bằng chứng MFA, KHÔNG bỏ xác thực: Mfa:Enabled=false mà
    /// request anonymous vẫn phải bị 401. Policy này chỉ khai requirement, không có
    /// RequireAuthenticatedUser, nên handler phải tự chặn ở nhánh chưa xác thực.</summary>
    [Fact]
    public async Task MfaDisabled_Anonymous_IsRejected_401()
    {
        var factory = IsolatedFactory();
        factory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:Mfa:Enabled", "false"));

        var client = factory.CreateClient();

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Forbidden)]
    public async Task PrivilegedMfaOptional_PasswordOnlyAdmin_StillRequiresPermission(
        bool hasPermission, HttpStatusCode expectedStatus)
    {
        using var factory = IsolatedFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Identity:Mfa:Enabled", "true");
            builder.UseSetting("Identity:Mfa:RequireForPrivilegedActions", "false");
        });
        if (hasPermission)
            await SeedAdminPermissionAsync(factory, "identity.roles.manage.global");
        else
            factory.Services.GetRequiredService<InMemoryUserStore>()
                .Seed(ActorId, "active", externalSubject: ExternalSubject);

        using var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateSessionWithIdTokenAsync(factory, ActorId,
            new Dictionary<string, object?>
            {
                ["sub"] = ExternalSubject,
                ["roles"] = new[] { "admin" },
                ["amr"] = new[] { "pwd" }
            });
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        using var response = await client.GetAsync("/api/v1/identity/roles");

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task PrivilegedMfaOptional_Anonymous_IsRejected_401()
    {
        using var factory = IsolatedFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Identity:Mfa:Enabled", "true");
            builder.UseSetting("Identity:Mfa:RequireForPrivilegedActions", "false");
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/identity/roles");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(true, true, HttpStatusCode.Forbidden)]
    [InlineData(false, true, HttpStatusCode.Created)]
    [InlineData(true, false, HttpStatusCode.Created)]
    public async Task GlobalOrganizationCreate_FollowsPrivilegedMfaConfiguration(
        bool enabled, bool requireForPrivilegedActions, HttpStatusCode expectedStatus)
    {
        using var factory = IsolatedFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Identity:Mfa:Enabled", enabled.ToString());
            builder.UseSetting("Identity:Mfa:RequireForPrivilegedActions", requireForPrivilegedActions.ToString());
        });
        await SeedAdminPermissionAsync(factory, "identity.organizations.manage.global");
        await SeedOrganizationOwnerRoleAsync(factory);
        var ownerId = SeedTargetUser(factory);

        using var client = await NewPasswordOnlyAdminClientAsync(factory);
        using var response = await client.PostAsJsonAsync("/api/v1/identity/organizations", new
        {
            legalName = "MFA Review Legal",
            displayName = "MFA Review Organization",
            slug = $"mfa-review-{Guid.NewGuid():N}",
            ownerUserId = ownerId
        });

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task MfaPolicyBypass_StillDoesNotSatisfyUnauthenticatedRequirement(
        bool enabled, bool requireForPrivilegedActions)
    {
        var requirement = new PrivilegedMfaRequirement();
        var context = new AuthorizationHandlerContext(
            [requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);
        var handler = new PrivilegedMfaAuthorizationHandler(
            new MfaOptions { Enabled = enabled, RequireForPrivilegedActions = requireForPrivilegedActions },
            NullLogger<PrivilegedMfaAuthorizationHandler>.Instance);

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public async Task Session_MfaRequirementReflectsConfiguration_WhileEvidenceRemainsAccurate(
        bool enabled, bool requireForPrivilegedActions, bool expectedRequirement)
    {
        using var factory = IsolatedFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Identity:Mfa:Enabled", enabled.ToString());
            builder.UseSetting("Identity:Mfa:RequireForPrivilegedActions", requireForPrivilegedActions.ToString());
        });
        await SeedAdminPermissionAsync(factory, "identity.roles.manage.global");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var passwordSecret = await TestSessionFactory.CreateSessionWithIdTokenAsync(factory, ActorId,
            new Dictionary<string, object?>
            {
                ["sub"] = ExternalSubject,
                ["roles"] = new[] { "admin" },
                ["amr"] = new[] { "pwd" }
            });
        var strongSecret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId);

        foreach (var (secret, authenticated, isMfa) in new[]
        {
            (passwordSecret, true, false),
            (strongSecret, true, true),
            ((string?)null, false, false)
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
            if (secret is not null)
                request.Headers.Add("Cookie", $"ticketing_session={secret}");
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var session = document.RootElement.GetProperty("data");
            Assert.Equal(authenticated, session.GetProperty("authenticated").GetBoolean());
            Assert.Equal(expectedRequirement, session.GetProperty("privilegedMfaRequired").GetBoolean());
            Assert.Equal(isMfa, session.GetProperty("isMfa").GetBoolean());
        }
    }

    /// <summary>Bằng chứng âm tính: bearer JWT TỰ KÝ khai admin + acr/amr phải bị 401
    /// (server validate chữ ký trước khi claim có nghĩa — client không tự gán được MFA).</summary>
    [Fact]
    public async Task ClientForgedBearer_WithMfaClaims_IsRejected_401()
    {
        var factory = IsolatedFactory();
        var client = factory.CreateClient();

        var payload = JsonSerializer.Serialize(new
        {
            sub = ExternalSubject,
            preferred_username = "attacker",
            roles = new[] { "admin" },
            acr = "phr",
            amr = new[] { "mfa" }
        });
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        // Header alg=none + "chữ ký" giả — token KHÔNG do Keycloak ký.
        var forged = $"eyJhbGciOiJub25lIn0.{encoded}.forged";

        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/users");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", forged);
        var res = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    /// <summary>Tài khoản thường (customer, không MFA) không bị ảnh hưởng ở endpoint thường.</summary>
    [Fact]
    public async Task NormalCustomer_WithoutMfa_Unaffected_OnRegularEndpoints()
    {
        var factory = IsolatedFactory();
        var orgId = Guid.NewGuid();
        var memberId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        store.AddOrgMember(orgId, memberId, "active");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, memberId); // customer, không MFA
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        // Endpoint phiên (thường) vẫn hoạt động.
        var sessionRes = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, sessionRes.StatusCode);

        // Endpoint OrgMember (không đặc quyền) vẫn mở cho member không MFA.
        var orgRes = await client.GetAsync($"/api/org/{orgId}/resource");
        Assert.Equal(HttpStatusCode.OK, orgRes.StatusCode);

        // Customer không có quyền trên endpoint admin → 403 do permission (không 500).
        var adminRes = await client.GetAsync("/api/v1/identity/users");
        Assert.Equal(HttpStatusCode.Forbidden, adminRes.StatusCode);
    }

    /// <summary>Cùng request deny lặp lại không sinh side effect ngoài contract; session vẫn dùng được.</summary>
    [Fact]
    public async Task RepeatedDeniedPrivilegedRequest_HasNoSideEffect()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.users.read.global");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, ActorId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        for (var i = 0; i < 2; i++)
        {
            var denied = await client.GetAsync("/api/v1/identity/users");
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        // Session không bị revoke/đổi trạng thái do bị deny.
        var sessionRes = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, sessionRes.StatusCode);

        // Cùng actor nhưng đăng nhập lại với MFA → được phép (không khóa vĩnh viễn).
        var mfaSecret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId, roles: ["admin"]);
        var mfaClient = factory.CreateClient();
        mfaClient.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={mfaSecret}");
        var allowed = await mfaClient.GetAsync("/api/v1/identity/users");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    /// <summary>Policy áp trên các controller đặc quyền khác (roles/permissions) — deny khi không MFA.</summary>
    [Fact]
    public async Task AdminRolesEndpoint_WithoutMfa_IsDenied_403()
    {
        var factory = IsolatedFactory();
        await SeedAdminPermissionAsync(factory, "identity.roles.manage.global");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, ActorId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var res = await client.GetAsync("/api/v1/identity/roles");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);

        var mfaSecret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId, roles: ["admin"]);
        var mfaClient = factory.CreateClient();
        mfaClient.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={mfaSecret}");
        var allowed = await mfaClient.GetAsync("/api/v1/identity/roles");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    /// <summary>Endpoint org-scoped (AdminOrgsController — org_owner/org admin) cũng yêu cầu MFA.</summary>
    [Fact]
    public async Task OrgScopedPrivilegedEndpoint_RequiresMfa()
    {
        var factory = IsolatedFactory();
        var orgId = await SeedOrgAdminAsync(factory, "identity.roles.manage.org");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, ActorId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        var denied = await client.GetAsync($"/api/v1/orgs/{orgId}/members/{ActorId}/roles");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var mfaSecret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId, roles: ["org_owner"]);
        var mfaClient = factory.CreateClient();
        mfaClient.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={mfaSecret}");
        var allowed = await mfaClient.GetAsync($"/api/v1/orgs/{orgId}/members/{ActorId}/roles");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    private static async Task<Guid> SeedOrgAdminAsync(WebApplicationFactory<Program> factory, string permissionKey)
    {
        var orgId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        store.AddOrgMember(orgId, ActorId, "active");
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        userStore.Seed(ActorId, "active", externalSubject: ExternalSubject);

        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        var perm = await permissions.GetByKeyAsync(permissionKey)
            ?? await permissions.CreateAsync(new CreatePermissionRequest(permissionKey, "identity", "organization"));
        var role = await roles.CreateAsync(new CreateRoleRequest($"org-admin-{Guid.NewGuid():N}", null, "organization"));
        await roles.AddPermissionAsync(role.Id, perm.Id);
        await userRoles.AssignAsync(ActorId, role.Id, orgId, null);
        return orgId;
    }

    private WebApplicationFactory<Program> IsolatedFactory() => _factory.UseInMemoryIdentity();

    private static async Task SeedAdminPermissionAsync(WebApplicationFactory<Program> factory, string permissionKey)
    {
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        userStore.Seed(ActorId, "active", externalSubject: ExternalSubject);
        var role = await roles.CreateAsync(new CreateRoleRequest($"global-admin-{Guid.NewGuid():N}", null, "global", IsSystem: false));
        var perm = await permissions.GetByKeyAsync(permissionKey)
            ?? await permissions.CreateAsync(new CreatePermissionRequest(permissionKey, "identity", "global"));
        await roles.AddPermissionAsync(role.Id, perm.Id);
        await userRoles.AssignAsync(ActorId, role.Id, null, null);
    }

    private static Guid SeedTargetUser(WebApplicationFactory<Program> factory)
    {
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var id = Guid.NewGuid();
        userStore.Seed(id, "active", externalSubject: id.ToString("N"));
        return id;
    }

    private static async Task SeedOrganizationOwnerRoleAsync(WebApplicationFactory<Program> factory)
    {
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var ownerPermission = await permissions.GetByKeyAsync("identity.roles.manage.org")
            ?? await permissions.CreateAsync(new CreatePermissionRequest(
                "identity.roles.manage.org", "identity", "organization"));
        var roleId = Guid.NewGuid();
        store.Roles[roleId] = new InMemoryRbacStore.RoleRow(
            roleId, "org_owner", null, "organization", true, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        store.RolePermissions[roleId] = new SortedSet<Guid> { ownerPermission.Id };
    }

    private static async Task<HttpClient> NewPasswordOnlyAdminClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, ActorId);
        var csrfResponse = await client.GetAsync("/api/v1/session");
        var setCookie = Assert.Single(csrfResponse.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        var xsrf = Uri.UnescapeDataString(setCookie["XSRF-TOKEN=".Length..setCookie.IndexOf(';')]);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={xsrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", xsrf);
        return client;
    }
}
