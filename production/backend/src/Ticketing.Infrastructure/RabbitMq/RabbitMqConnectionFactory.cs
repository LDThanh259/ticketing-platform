using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Implementation IRabbitMqConnectionFactory với lazy connection + auto recovery.
/// </summary>
public sealed class RabbitMqConnectionFactory : IRabbitMqConnectionFactory
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqConnectionFactory> _logger;
    private readonly object _connectionLock = new();
    private IConnection? _connection;

    public RabbitMqConnectionFactory(
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqConnectionFactory> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public IConnection? GetConnection()
    {
        if (_connection is not null)
            return _connection;

        lock (_connectionLock)
            return _connection ??= CreateConnection();
    }

    private IConnection? CreateConnection()
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.HostName))
        {
            _logger.LogWarning(
                "RabbitMQ is not enabled or HostName is missing; connection will not be created.");
            return null;
        }

        try
        {
            var factory = new ConnectionFactory
            {
                HostName = _options.HostName,
                Port = _options.Port,
                UserName = _options.UserName,
                Password = _options.Password,
                VirtualHost = _options.VirtualHost,
                AutomaticRecoveryEnabled = true
            };

            var connection = factory.CreateConnectionAsync().GetAwaiter().GetResult();
            _logger.LogInformation(
                "Connected to RabbitMQ at {Host}:{Port}{VirtualHost}",
                _options.HostName, _options.Port, _options.VirtualHost);
            return connection;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to RabbitMQ; publisher/consumer disabled.");
            return null;
        }
    }
}

