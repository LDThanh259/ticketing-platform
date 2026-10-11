using System.Text.Json;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Media.Domain.Events;

namespace Ticketing.Media.Application;

/// <summary>
/// Acknowledges the media.ready integration event. The media state is already committed by
/// the transcode worker; no local side effect is required when there is no downstream handler.
/// Keeping an explicit consumer prevents this supported event from being retried to quarantine.
/// </summary>
public sealed class MediaReadyConsumer(ILogger<MediaReadyConsumer> logger) : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string EventType => "media.ready";
    public string ConsumerName => "media:ready-event";

    public Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var evt = JsonSerializer.Deserialize<MediaReadyEvent>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException($"Cannot deserialize MediaReadyEvent from message {message.Id}");
        logger.LogInformation("Media asset {MediaId} is ready for downstream use.", evt.MediaId);
        return Task.CompletedTask;
    }
}
