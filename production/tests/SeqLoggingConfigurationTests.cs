using Microsoft.Extensions.Configuration;
using Ticketing.Api;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class SeqLoggingConfigurationTests
{
    [Fact]
    public void Resolve_ReturnsNullWhenSeqUrlIsMissing()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Seq:ApiKey"] = "test-key",
            ["Seq:MinimumLevel"] = "Warning"
        });

        Assert.Null(SeqLoggingConfiguration.Resolve(configuration));
    }

    [Fact]
    public void Resolve_ReturnsBoundedOptionsForValidConfiguration()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Seq:ServerUrl"] = "http://seq:5341/",
            ["Seq:ApiKey"] = " test-key ",
            ["Seq:MinimumLevel"] = "error"
        });

        var options = SeqLoggingConfiguration.Resolve(configuration);

        Assert.NotNull(options);
        Assert.Equal("http://seq:5341", options.ServerUrl);
        Assert.Equal("test-key", options.ApiKey);
        Assert.Equal(Serilog.Events.LogEventLevel.Error, options.MinimumLevel);
    }

    [Fact]
    public void Resolve_DefaultsToWarningWhenMinimumLevelIsMissing()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Seq:ServerUrl"] = "http://seq:5341",
            ["Seq:ApiKey"] = "test-key"
        });

        var options = SeqLoggingConfiguration.Resolve(configuration);

        Assert.NotNull(options);
        Assert.Equal(Serilog.Events.LogEventLevel.Warning, options.MinimumLevel);
    }

    [Theory]
    [InlineData("Seq:ApiKey", "", "Seq:ApiKey is required")]
    [InlineData("Seq:MinimumLevel", "Verbosee", "Seq:MinimumLevel must be one of")]
    public void Resolve_RejectsIncompleteConfiguration(string key, string value, string expectedError)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Seq:ServerUrl"] = "http://seq:5341",
            ["Seq:ApiKey"] = "test-key",
            ["Seq:MinimumLevel"] = "Warning"
        };
        settings[key] = value;
        var configuration = BuildConfiguration(settings);

        var error = Assert.Throws<InvalidOperationException>(() =>
            SeqLoggingConfiguration.Resolve(configuration));

        Assert.Contains(expectedError, error.Message);
        Assert.DoesNotContain("test-key", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("seq:5341")]
    [InlineData("ftp://seq:5341")]
    [InlineData("http://user:pass@seq:5341")]
    [InlineData("http://seq:5341?token=secret")]
    [InlineData("http://seq:5341#fragment")]
    public void Resolve_RejectsUnsafeServerUrls(string serverUrl)
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Seq:ServerUrl"] = serverUrl,
            ["Seq:ApiKey"] = "test-key"
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            SeqLoggingConfiguration.Resolve(configuration));

        Assert.Contains("Seq:ServerUrl", error.Message);
        Assert.DoesNotContain("test-key", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static IConfiguration BuildConfiguration(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
}
