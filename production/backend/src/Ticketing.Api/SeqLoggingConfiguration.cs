using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Events;

namespace Ticketing.Api;

/// <summary>
/// Optional, bounded Seq sink for production log inspection.
/// The sink is deliberately opt-in: no server URL means Console/File logging is unchanged.
/// </summary>
internal static class SeqLoggingConfiguration
{
    public const string ServerUrlKey = "Seq:ServerUrl";
    public const string ApiKeyKey = "Seq:ApiKey";
    public const string MinimumLevelKey = "Seq:MinimumLevel";

    private const int BatchPostingLimit = 50;
    private const int QueueSizeLimit = 1_000;
    private const long EventBodyLimitBytes = 256 * 1024;
    private static readonly TimeSpan BatchPeriod = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Validates the optional Seq settings without leaking the configured API key.
    /// Returns <see langword="null"/> when Seq is disabled.
    /// </summary>
    public static SeqLoggingOptions? Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var serverUrl = configuration[ServerUrlKey]?.Trim();
        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            return null;
        }

        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new InvalidOperationException(
                "Seq:ServerUrl must be an absolute HTTP or HTTPS URL when Seq logging is enabled.");
        }

        if (!string.IsNullOrWhiteSpace(uri.UserInfo) ||
            !string.IsNullOrWhiteSpace(uri.Query) ||
            !string.IsNullOrWhiteSpace(uri.Fragment))
        {
            throw new InvalidOperationException(
                "Seq:ServerUrl must not contain user info, a query string, or a fragment.");
        }

        var apiKey = configuration[ApiKeyKey]?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "Seq:ApiKey is required when Seq logging is enabled.");
        }

        var minimumLevel = ParseMinimumLevel(configuration[MinimumLevelKey]);
        return new SeqLoggingOptions(uri.AbsoluteUri.TrimEnd('/'), apiKey, minimumLevel);
    }

    /// <summary>
    /// Adds the bounded Seq sink to an existing Serilog configuration.
    /// The caller must invoke validation first or use <see cref="Resolve"/> before calling this method.
    /// </summary>
    public static LoggerConfiguration AddSeqSink(LoggerConfiguration loggerConfiguration, SeqLoggingOptions options)
    {
        ArgumentNullException.ThrowIfNull(loggerConfiguration);
        ArgumentNullException.ThrowIfNull(options);

        return loggerConfiguration.WriteTo.Seq(
            serverUrl: options.ServerUrl,
            restrictedToMinimumLevel: options.MinimumLevel,
            batchPostingLimit: BatchPostingLimit,
            period: BatchPeriod,
            apiKey: options.ApiKey,
            eventBodyLimitBytes: EventBodyLimitBytes,
            queueSizeLimit: QueueSizeLimit);
    }

    private static LogEventLevel ParseMinimumLevel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return LogEventLevel.Warning;
        }

        if (!Enum.TryParse<LogEventLevel>(value.Trim(), ignoreCase: true, out var level) ||
            !Enum.IsDefined(level))
        {
            throw new InvalidOperationException(
                "Seq:MinimumLevel must be one of Verbose, Debug, Information, Warning, Error, or Fatal.");
        }

        return level;
    }
}

internal sealed record SeqLoggingOptions(string ServerUrl, string ApiKey, LogEventLevel MinimumLevel);
