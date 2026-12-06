using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Ticketing.Ticketing.Application.Qr;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class TicketQrConfigurationTests
{
    [Theory]
    [InlineData("production/.env.example")]
    [InlineData("production/.env.vps.example")]
    [InlineData("production/docker-compose.yml")]
    public void DeploymentDefaults_BindQrExpiryBufferAsTwentyFourHours(string source)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
               && !File.Exists(Path.Combine(directory.FullName, "production", "docker-compose.yml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        var text = File.ReadAllText(Path.Combine(directory.FullName, source));
        var pattern = source.EndsWith(".yml", StringComparison.Ordinal)
            ? @"^\s*Ticketing__Qr__ExpiryBuffer:\s*\$\{TICKETING_QR_EXPIRY_BUFFER:-([^}]+)\}"
            : @"^TICKETING_QR_EXPIRY_BUFFER=([^\r\n]+)";
        var match = Regex.Match(text, pattern, RegexOptions.Multiline);
        Assert.True(match.Success, $"QR expiry buffer default missing from {source}.");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ticketing:Qr:ExpiryBuffer"] = match.Groups[1].Value.Trim()
            })
            .Build();
        var options = configuration.GetSection(QrSigningOptions.SectionName).Get<QrSigningOptions>();

        Assert.NotNull(options);
        Assert.Equal(TimeSpan.FromHours(24), options.ExpiryBuffer);
    }
}
