namespace Ticketing.Api.Outbox;

// Minimal outbox repository placeholder - replace with Dapper/EF implementation
public sealed class OutboxRepository
{
    private readonly IConfiguration _configuration;

    public OutboxRepository(IConfiguration configuration) => _configuration = configuration;

    public Task WriteAsync(string topic, string payload)
    {
        // Write to outbox table - placeholder
        return Task.CompletedTask;
    }

    public Task<IEnumerable<string>> GetUnpublishedAsync(int limit = 100)
    {
        // Return list of payload identifiers to publish
        return Task.FromResult(Enumerable.Empty<string>());
    }
}