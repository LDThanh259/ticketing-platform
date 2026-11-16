using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Implementation IRabbitMqConnectionFactory với lazy connection + auto recovery.
/// </summary>
public sealed class RabbitMqConnectionFactory : IRabbitMqConnectionFactory, IAsyncDisposable
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqConnectionFactory> _logger;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private IConnection? _connection;
    public bool Enabled => _options.Enabled;

    public RabbitMqConnectionFactory(
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqConnectionFactory> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public IConnection? GetConnection()
    {
        try { return GetConnectionAsync().GetAwaiter().GetResult(); }
        catch (Exception ex) when (!RabbitMqFailure.IsPermanent(ex))
        {
            _logger.LogWarning("RabbitMQ connection unavailable ({ErrorType}); a later attempt may retry.", ex.GetType().Name);
            return null;
        }
    }

    public async Task<IConnection?> GetConnectionAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled) return null;
        if (string.IsNullOrWhiteSpace(_options.HostName))
            throw new InvalidOperationException("RabbitMq:HostName is required when RabbitMQ is enabled.");
        if (_connection is not null) return _connection;
        await _connectionLock.WaitAsync(ct);
        try
        {
            if (_connection is not null) return _connection;
            var factory = new ConnectionFactory
            {
                HostName = _options.HostName,
                Port = _options.Port,
                UserName = _options.UserName,
                Password = _options.Password,
                VirtualHost = _options.VirtualHost,
                AutomaticRecoveryEnabled = true,
                RequestedConnectionTimeout = TimeSpan.FromSeconds(10)
            };

            var connection = await factory.CreateConnectionAsync(ct);
            _logger.LogInformation(
                "Connected to RabbitMQ at {Host}:{Port}{VirtualHost}",
                _options.HostName, _options.Port, _options.VirtualHost);
            return _connection = connection;
        }
        finally { _connectionLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
        _connectionLock.Dispose();
    }
}

