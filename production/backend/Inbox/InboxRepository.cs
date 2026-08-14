namespace Ticketing.Api.Inbox;

// Minimal inbox repository placeholder - replace with actual persistence
public sealed class InboxRepository
{
    private readonly IConfiguration _configuration;

    public InboxRepository(IConfiguration configuration) => _configuration = configuration;

    public Task MarkProcessedAsync(string id)
    {
        // Mark message processed
        return Task.CompletedTask;
    }

    public Task<bool> IsProcessedAsync(string id)
    {
        return Task.FromResult(false);
    }
}