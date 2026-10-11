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
        var consumer = new MediaDeletedConsumer(storage, NullLogger<MediaDeletedConsumer>.Instance);

        await consumer.HandleAsync(CreateMessage(evt), CancellationToken.None);

        Assert.Equal(evt.StorageKey, storage.DeletedKey);
    }

    [Fact]
    public async Task HandleAsync_DeletesVariantStorageKeys()
    {
        var storage = new RecordingStorageProvider();
        var keys = new[] { "catalog/2026/09/file.png", "catalog/2026/09/file.png.thumb-200.png" };
        var evt = new MediaDeletedEvent(
            Guid.NewGuid(), "Catalog", Guid.NewGuid(), keys[0], DateTimeOffset.UtcNow, keys);
        var consumer = new MediaDeletedConsumer(storage, NullLogger<MediaDeletedConsumer>.Instance);

        await consumer.HandleAsync(CreateMessage(evt), CancellationToken.None);

        Assert.Equal(keys, storage.DeletedKeys);
    }

    private static OutboxMessage CreateMessage(MediaDeletedEvent evt) => new(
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

    private sealed class RecordingStorageProvider : IStorageProvider
    {
        public List<string> DeletedKeys { get; } = [];
        public string? DeletedKey => DeletedKeys.LastOrDefault();

        public bool SupportsPresignedUrl => false;

        public Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct) =>
            Task.FromResult(key);

        public Task<Stream> GetAsync(string key, CancellationToken ct) =>
            Task.FromResult<Stream>(new MemoryStream());

        public Task DeleteAsync(string key, CancellationToken ct)
        {
            DeletedKeys.Add(key);
            return Task.CompletedTask;
        }

        public Task<string?> GetPresignedUploadUrlAsync(string key, TimeSpan expiry, CancellationToken ct) =>
            Task.FromResult<string?>(null);

        public Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct) =>
            Task.FromResult<string?>(null);
    }
}
