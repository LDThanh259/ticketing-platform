using System.Text.Json;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Events;

namespace Ticketing.Media.Application;

public sealed class MediaDeletedConsumer(
    IStorageProvider storage,
    ILogger<MediaDeletedConsumer> logger) : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string EventType => "media.deleted";

    public string ConsumerName => "media:physical-delete";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var evt = JsonSerializer.Deserialize<MediaDeletedEvent>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException($"Cannot deserialize MediaDeletedEvent from message {message.Id}");

        var storageKeys = evt.StorageKeys is { Count: > 0 } ? evt.StorageKeys : [evt.StorageKey];
        foreach (var storageKey in storageKeys)
        {
            try
            {
                await storage.DeleteAsync(storageKey, ct);
            }
            catch (FileNotFoundException)
            {
                logger.LogInformation("Media object {StorageKey} for asset {MediaId} already deleted.", storageKey, evt.MediaId);
            }
            catch (DirectoryNotFoundException)
            {
                logger.LogInformation("Media object {StorageKey} for asset {MediaId} already deleted.", storageKey, evt.MediaId);
            }
        }
    }
}
