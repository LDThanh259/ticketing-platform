using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

/// <summary>
/// Unit tests cho policy mapping "verified" acr/amr (IDENTITY-042):
///   - AuthenticationStrengthEvaluator: bảng quyết định strong/not-strong.
///   - SessionService.GetPrincipalFromSession: evidence acr/amr từ token server
///     (id token + bổ sung access token) được đưa vào principal.
/// </summary>
public class AuthenticationStrengthTests
{
    private static readonly MfaOptions DefaultMfa = new();

    [Fact]
    public void NoAuthClaims_IsNotStrong()
    {
        Assert.False(Evaluate(Array.Empty<(string Type, string Value)>()).IsStrong);
    }

    [Fact]
    public void AcrPhr_IsStrong()
    {
        var evidence = Evaluate([("acr", "phr")]);
        Assert.True(evidence.IsStrong);
        Assert.Contains("phr", evidence.Acr);
    }

    [Fact]
    public void AcrNotInVerifiedSet_IsNotStrong()
    {
        Assert.False(Evaluate([("acr", "1")]).IsStrong);
        Assert.False(Evaluate([("acr", "0")]).IsStrong);
    }

    [Fact]
    public void AmrMfa_IsStrong_WithoutAcr()
    {
        Assert.True(Evaluate([("amr", "mfa")]).IsStrong);
        Assert.True(Evaluate([("amr", "otp")]).IsStrong);
        Assert.True(Evaluate([("amr", "webauthn")]).IsStrong);
    }

    [Fact]
    public void AmrPasswordOnly_IsNotStrong()
    {
        Assert.False(Evaluate([("amr", "pwd")]).IsStrong);
        // acr ngoài danh sách + password đơn vẫn không phải MFA.
        Assert.False(Evaluate([("acr", "1"), ("amr", "pwd")]).IsStrong);
    }

    [Fact]
    public void AcrAndAmrMixed_IsStrong()
    {
        Assert.True(Evaluate([("acr", "phr"), ("amr", "pwd")]).IsStrong);
    }

    [Fact]
    public void ComparisonIsCaseInsensitive()
    {
        Assert.True(Evaluate([("acr", "PHR")]).IsStrong);
        Assert.True(Evaluate([("amr", "MFA")]).IsStrong);
    }

    [Fact]
    public void OptionsOverride_VerifiedAcrValues_IsHonored()
    {
        var options = new MfaOptions { VerifiedAcrValues = ["aal2"], MfaAmrValues = ["otp"] };
        Assert.True(Evaluate([("acr", "aal2")], options).IsStrong);
        // "phr" không còn được công nhận khi realm cấu hình khác.
        Assert.False(Evaluate([("acr", "phr")], options).IsStrong);
        Assert.False(Evaluate([("amr", "mfa")], options).IsStrong);
        Assert.True(Evaluate([("amr", "otp")], options).IsStrong);
    }

    [Fact]
    public void GetRoleClaims_UnionsRolesAndClaimTypesRole()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("roles", "admin"),
            new Claim("roles", "org_owner"),
            new Claim(ClaimTypes.Role, "support")
        ]));

        var roles = AuthenticationStrengthEvaluator.GetRoleClaims(principal);

        Assert.Contains("admin", roles);
        Assert.Contains("org_owner", roles);
        Assert.Contains("support", roles);
    }

    [Fact]
    public void Principal_MergesAcrAmrFromAccessToken_WhenIdTokenLacksThem()
    {
        var svc = BuildSessionService();
        var session = new SessionData
        {
            SessionId = "session-x",
            UserId = Guid.NewGuid(),
            AuthStrength = "oidc",
            IdToken = BuildToken(new { sub = "ext-1", roles = new[] { "admin" } }),
            AccessToken = BuildToken(new { sub = "ext-1", acr = "phr", amr = new[] { "mfa", "pwd" } }),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };

        var principal = svc.GetPrincipalFromSession(session);

        Assert.NotNull(principal);
        Assert.Equal("phr", principal!.FindFirstValue("acr"));
        Assert.Contains("mfa", principal.FindAll("amr").Select(c => c.Value));
        Assert.True(AuthenticationStrengthEvaluator.Evaluate(principal, DefaultMfa).IsStrong);
    }

    [Fact]
    public void Principal_DoesNotOverrideIdTokenAcr_WithAccessToken()
    {
        var svc = BuildSessionService();
        var session = new SessionData
        {
            SessionId = "session-y",
            UserId = Guid.NewGuid(),
            AuthStrength = "oidc",
            IdToken = BuildToken(new { sub = "ext-1", acr = "1", amr = new[] { "pwd" } }),
            AccessToken = BuildToken(new { sub = "ext-1", acr = "phr", amr = new[] { "mfa" } }),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };

        var principal = svc.GetPrincipalFromSession(session);

        Assert.NotNull(principal);
        // id_token là nguồn claim chính; access token không ghi đè giá trị đã có.
        Assert.Equal("1", principal!.FindFirstValue("acr"));
        Assert.False(AuthenticationStrengthEvaluator.Evaluate(principal, DefaultMfa).IsStrong);
    }

    [Fact]
    public void Principal_WithoutAnyAuthClaims_IsNotStrong()
    {
        var svc = BuildSessionService();
        var session = new SessionData
        {
            SessionId = "session-z",
            UserId = Guid.NewGuid(),
            AuthStrength = "oidc",
            IdToken = BuildToken(new { sub = "ext-1", roles = new[] { "customer" } }),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };

        var principal = svc.GetPrincipalFromSession(session);

        Assert.NotNull(principal);
        Assert.False(AuthenticationStrengthEvaluator.Evaluate(principal!, DefaultMfa).IsStrong);
    }

    private static AuthenticationStrengthEvidence Evaluate((string Type, string Value)[] claims, MfaOptions? options = null)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value))));
        return AuthenticationStrengthEvaluator.Evaluate(principal, options ?? DefaultMfa);
    }

    private static SessionService BuildSessionService()
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => new FakeHandler("{}"))
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));
        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false });
        services.AddSingleton(new AuthServerOptions { Issuer = "http://localhost/", BffClientSecret = "bff-secret" });
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddSingleton<IUserProvisioningService, InMemoryUserProvisioningService>();
        services.AddSingleton<IUserStatusService, InMemoryUserStatusService>();
        services.AddSingleton<SessionService>();
        return services.BuildServiceProvider().GetRequiredService<SessionService>();
    }

    private static string BuildToken(object payload)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJub25lIn0.{encoded}.";
    }
}
