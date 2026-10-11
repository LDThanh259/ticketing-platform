using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Validation.AspNetCore;
using Ticketing.Identity;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class BearerDualIssuerTests
{
    private const string KeycloakIssuer = "http://localhost:8080/realms/ticket-dev";
    private const string OpenIddictIssuer = "http://localhost:5000/";
    private const string Audience = "ticketing-api";

    [Fact]
    public void Selector_RoutesKnownIssuersAndSingleIssuerModes()
    {
        Assert.Equal("KeycloakBearer", Select(Token(KeycloakIssuer), "Dual"));
        Assert.Equal(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme, Select(Token(OpenIddictIssuer), "Dual"));
        Assert.Equal("KeycloakBearer", Select(Token("http://unknown.local/"), "Dual"));
        Assert.Equal("KeycloakBearer", Select(Token(OpenIddictIssuer), "Keycloak"));
        Assert.Equal(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme, Select(Token(KeycloakIssuer), "OpenIddict"));
    }

    [Fact]
    public void KeycloakValidation_AcceptsExpectedIssuerAudienceAndSignature()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa);

        var principal = Validate(Token(KeycloakIssuer, Audience, key), Parameters(key));

        Assert.Equal("user-1", principal.FindFirst("sub")?.Value);
        Assert.Equal("admin", principal.FindFirst("roles")?.Value);
    }

    [Theory]
    [InlineData("http://wrong-issuer.local/", Audience)]
    [InlineData(KeycloakIssuer, "wrong-api")]
    public void KeycloakValidation_RejectsWrongIssuerOrAudience(string issuer, string audience)
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa);

        Assert.ThrowsAny<SecurityTokenException>(() => Validate(Token(issuer, audience, key), Parameters(key)));
    }

    [Fact]
    public void KeycloakValidation_RejectsExpiredToken()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa);

        Assert.Throws<SecurityTokenExpiredException>(() => Validate(Token(KeycloakIssuer, Audience, key, DateTime.UtcNow.AddHours(-1)), Parameters(key)));
    }

    [Fact]
    public void KeycloakValidation_RejectsSelfSignedToken()
    {
        using var trusted = RSA.Create(2048);
        using var attacker = RSA.Create(2048);

        Assert.ThrowsAny<SecurityTokenException>(() => Validate(
            Token(KeycloakIssuer, Audience, new RsaSecurityKey(attacker)),
            Parameters(new RsaSecurityKey(trusted))));
    }

    [Fact]
    public void NormalizeBearerClaims_AddsMissingCanonicalClaimsWithoutUnioningIssuers()
    {
        var identity = new ClaimsIdentity([
            new Claim("iss", KeycloakIssuer),
            new Claim("client_id", "ticketing-machine-test"),
            new Claim(ClaimTypes.Role, "support")
        ], "KeycloakBearer");
        var principal = new ClaimsPrincipal(identity);

        IdentityModuleExtensions.NormalizeBearerClaims(principal);

        Assert.Equal("ticketing-machine-test", principal.FindFirst("sub")?.Value);
        Assert.Equal("client_credentials", principal.FindFirst("auth_strength")?.Value);
        Assert.Contains(principal.FindAll("roles"), c => c.Value == "support");
        Assert.Single(principal.FindAll("iss"));
    }

    private static string Select(string token, string mode) =>
        IdentityModuleExtensions.SelectBearerScheme($"Bearer {token}", KeycloakIssuer, OpenIddictIssuer, mode);

    private static TokenValidationParameters Parameters(SecurityKey key)
    {
        var parameters = IdentityModuleExtensions.BuildBearerTokenValidationParameters(KeycloakIssuer, Audience);
        parameters.IssuerSigningKey = key;
        return parameters;
    }

    private static ClaimsPrincipal Validate(string token, TokenValidationParameters parameters) =>
        new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, parameters, out _);

    private static string Token(string issuer) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        issuer: issuer,
        audience: Audience,
        claims: [new Claim("sub", "user-1")],
        expires: DateTime.UtcNow.AddMinutes(5)));

    private static string Token(string issuer, string audience, SecurityKey key, DateTime? expires = null) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: [new Claim("sub", "user-1"), new Claim("roles", "admin")],
            expires: expires ?? DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.RsaSha256)));
}
