using System.Text;
using Microsoft.Extensions.Configuration;
using Ticketing.Identity;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class AuthOptionsTests
{
    [Fact]
    public void VpsOverrides_AllowPublicAndRelativeDestinations_WithoutRetainingLocalhostDefaults()
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes("""
            {
              "Auth": {
                "AllowedReturnUrls": [
                  "http://localhost:3000", "http://localhost:3000/",
                  "http://localhost:5173", "http://localhost:5173/",
                  "http://localhost:5174", "http://localhost:5174/",
                  "/", "/admin/identity"
                ]
              }
            }
            """));
        const string origin = "https://tickets.example.test";
        var overrides = Enumerable.Range(0, 6).ToDictionary(
            index => $"Auth:AllowedReturnUrls:{index}",
            index => (string?)(origin + (index % 2 == 0 ? "" : "/")));
        var configuration = new ConfigurationBuilder()
            .AddJsonStream(json)
            .AddInMemoryCollection(overrides)
            .Build();

        var options = configuration.GetSection("Auth").Get<AuthOptions>()!;

        const string destination = origin + "/admin/identity?tab=roles#permissions";
        Assert.Equal(destination, options.ResolveReturnUrl(destination));
        Assert.Equal("/account/security?tab=mfa", options.ResolveReturnUrl("/account/security?tab=mfa"));
        foreach (var rejected in new[]
                 {
                     "http://localhost:3000/admin", "http://localhost:5173/admin",
                     "http://localhost:5174/admin", "https://foreign.invalid/admin",
                     "https://admin.example.test/admin", "https://tickets.example.test.evil.invalid/admin",
                     "http://tickets.example.test/admin", "https://tickets.example.test:8443/admin"
                 })
        {
            Assert.Throws<InvalidOperationException>(() => options.ResolveReturnUrl(rejected));
        }
    }

    [Fact]
    public void NoConfiguredAbsoluteReturnUrls_AllowsOnlyRelativeDestinations()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:CallbackPath"] = "/auth/callback"
            })
            .Build();
        var options = configuration.GetSection("Auth").Get<AuthOptions>()!;

        Assert.Equal("/", options.ResolveReturnUrl(null));
        Assert.Equal("/account/security", options.ResolveReturnUrl("/account/security"));
        foreach (var rejected in new[]
                 {
                     "http://localhost:3000/admin", "http://localhost:5173/admin",
                     "http://localhost:5174/admin", "https://tickets.example.test/admin",
                     "//foreign.invalid/admin"
                 })
        {
            Assert.Throws<InvalidOperationException>(() => options.ResolveReturnUrl(rejected));
        }
    }
}
