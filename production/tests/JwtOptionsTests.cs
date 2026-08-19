using Ticketing.Identity;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class JwtOptionsTests
{
    [Fact]
    public void Validate_AllowsConfiguredAuthorityAndAudience()
    {
        var options = new JwtOptions
        {
            Authority = "http://localhost:8080/realms/ticket-dev",
            Audience = "ticketing-api",
            RequireHttpsMetadata = false
        };

        options.Validate();
    }

    [Theory]
    [InlineData("", "ticketing-api")]
    [InlineData("http://localhost:8080/realms/ticket-dev", "")]
    public void Validate_RejectsMissingRequiredJwtSettings(string authority, string audience)
    {
        var options = new JwtOptions
        {
            Authority = authority,
            Audience = audience
        };

        Assert.Throws<InvalidOperationException>(() => options.Validate());
    }
}
