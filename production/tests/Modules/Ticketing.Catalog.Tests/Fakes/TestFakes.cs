using Npgsql;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Options;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Outbox;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Tests.Fakes;

/// <summary>
/// Stub IMediaReader — mô phỏng application service của Media module.
/// Chỉ asset nằm trong <see cref="ReadyAssets"/> mới được coi là tồn tại/Ready
/// và thuộc ownerModule "Catalog". Ghi lại mọi lời gọi AttachOwnerAsync để assert.
/// </summary>
public sealed class StubMediaReader : IMediaReader
{
    public HashSet<Guid> ReadyAssets { get; } = new();
    public List<(Guid MediaId, string OwnerModule, Guid OwnerEntityId)> AttachCalls { get; } = new();
    private readonly HashSet<(Guid MediaId, string OwnerModule, Guid OwnerEntityId)> _attachedOwners = new();

    public Task<bool> ExistsAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        CancellationToken cancellationToken = default)
        => Task.FromResult(ReadyAssets.Contains(mediaId));

    public Task<bool> ExistsImageAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        CancellationToken cancellationToken = default)
        => Task.FromResult(ReadyAssets.Contains(mediaId));

    public Task AttachOwnerAsync(
        Guid mediaId,
        string ownerModule,
        Guid ownerEntityId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        if (_attachedOwners.Add((mediaId, ownerModule, ownerEntityId)))
            AttachCalls.Add((mediaId, ownerModule, ownerEntityId));
        return Task.CompletedTask;
    }

    /// <summary>Tạo sẵn một banner media "đã upload thành công".</summary>
    public Guid AddReadyBanner()
    {
        var id = Guid.NewGuid();
        ReadyAssets.Add(id);
        return id;
    }
}

/// <summary>
/// Stub ISeatMapReader — mô phỏng MapDefinition section capacity (read-only reference).
/// Seed bằng <see cref="SeedSection"/>; section chưa seed ⇒ trả null (không tồn tại/chưa publish).
/// </summary>
public sealed class StubSeatMapReader : ISeatMapReader
{
    private readonly Dictionary<Guid, int> _capacities = new();
    private readonly Dictionary<Guid, Guid> _venues = new();

    public void SeedSection(Guid sectionId, int capacity, Guid? venueId = null)
    {
        _capacities[sectionId] = capacity;
        if (venueId is { } id) _venues[sectionId] = id;
    }

    public Task<int?> GetSectionCapacityAsync(Guid sectionId, CancellationToken cancellationToken = default)
        => Task.FromResult(_capacities.TryGetValue(sectionId, out var capacity) ? capacity : (int?)null);

    public Task<Guid?> GetSectionVenueIdAsync(Guid sectionId, CancellationToken cancellationToken = default)
        => Task.FromResult(_venues.TryGetValue(sectionId, out var venueId) ? venueId : (Guid?)null);
}

/// <summary>
/// Fake IOutboxRepository ghi nguyên trạng payload object vào list để assert trực tiếp
/// (không cần deserialize JSON). Mô phỏng đúng hợp đồng của IOutboxRepository.
/// </summary>
public sealed class FakeOutboxRepository : IOutboxRepository
{
    public List<(string AggregateType, string AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }

    public Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken ct = default)
        => WriteAsync(aggregateType, aggregateId, eventType, payload, ct);

    public Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OutboxMessage>>(Array.Empty<OutboxMessage>());

    public Task MarkPublishedAsync(Guid id, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<long> GetBacklogCountAsync(CancellationToken ct = default)
        => Task.FromResult(0L);
}

/// <summary>Bộ phụ thuộc dùng chung cho integration tests của Catalog.</summary>
public sealed class CatalogTestHarness
{
    public ICatalogRepository Repository { get; }
    public StubMediaReader Media { get; } = new();
    public StubSeatMapReader SeatMap { get; } = new();
    public FakeOutboxRepository Outbox { get; } = new();
    public InMemoryAuditLogService Audit { get; } = new();
    public CatalogOptions Options { get; set; } = new();

    public CatalogTestHarness(ICatalogRepository repository) => Repository = repository;

    /// <summary>Một banner media hợp lệ đã sẵn sàng.</summary>
    public Guid Banner() => Media.AddReadyBanner();
}
