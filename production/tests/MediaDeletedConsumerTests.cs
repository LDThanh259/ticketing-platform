using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Events;
using Xunit;

public sealed class MediaDeletedConsumerTests
{
    [Fact]
    public async Task HandleAsync_DeletesStorageKey()
    {
        var storage = new RecordingStorageProvider();
        var evt = new MediaDeletedEvent(
            Guid.NewGuid(), "Catalog", Guid.NewGuid(), "catalog/2026/09/file.png", DateTimeOffset.UtcNow);
        var message = new OutboxMessage(
            Guid.NewGuid(),
            "media",
            evt.MediaId.ToString("D"),
            "media.deleted",
            JsonSerializer.Serialize(evt),
            DateTimeOffset.UtcNow,
            null,
            0,
            DateTimeOffset.UtcNow,
            null,
            null);
        var consumer = new MediaDeletedConsumer(storage, NullLogger<MediaDeletedConsumer>.Instance);

        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal(evt.StorageKey, storage.DeletedKey);
    }

    private sealed class RecordingStorageProvider : IStorageProvider
    {
        public string? DeletedKey { get; private set; }

        public bool SupportsPresignedUrl => false;

        public Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct) =>
            Task.FromResult(key);

        public Task<Stream> GetAsync(string key, CancellationToken ct) =>
            Task.FromResult<Stream>(new MemoryStream());

        public Task DeleteAsync(string key, CancellationToken ct)
        {
            DeletedKey = key;
            return Task.CompletedTask;
        }

        public Task<string?> GetPresignedUploadUrlAsync(string key, TimeSpan expiry, CancellationToken ct) =>
            Task.FromResult<string?>(null);

        public Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct) =>
            Task.FromResult<string?>(null);
    }
}
