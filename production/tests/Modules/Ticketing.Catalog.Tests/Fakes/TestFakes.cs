using Npgsql;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Options;
using Ticketing.Core.Contracts;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Money;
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

    public Task MarkPublicMapImageAsync(
        Guid mediaId,
        Guid mapVersionId,
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>Tạo sẵn một banner media "đã upload thành công".</summary>
    public Guid AddReadyBanner()
    {
        var id = Guid.NewGuid();
        ReadyAssets.Add(id);
        return id;
    }
}

public sealed class StubMapVersionReader : IMapVersionReader
{
    private readonly Dictionary<Guid, VenueMapDto> _maps = new();

    public Func<Guid, Task>? BeforeRead { get; set; }
    public Dictionary<Guid, long> LiveRevisions { get; } = new();

    public void Seed(Guid versionId, VenueMapDto map)
    {
        _maps[versionId] = map;
        LiveRevisions[map.VenueId] = map.Version;
    }

    public async Task<VenueMapDto?> GetMapAsync(Guid versionId, CancellationToken cancellationToken = default)
    {
        if (BeforeRead is not null)
            await BeforeRead(versionId);
        return _maps.TryGetValue(versionId, out var map) ? map : null;
    }

    public Task<long> GetLiveRevisionAsync(Guid venueId, CancellationToken cancellationToken = default)
        => Task.FromResult(LiveRevisions.GetValueOrDefault(venueId));
}

/// <summary>
/// Fake IOutboxRepository ghi nguyên trạng payload object vào list để assert trực tiếp
/// (không cần deserialize JSON). Mô phỏng đúng hợp đồng của IOutboxRepository.
/// </summary>
public sealed class FakeOutboxRepository : IOutboxRepository
{
    public List<(string AggregateType, string AggregateId, string EventType, object Payload)> Written { get; } = new();
    public Func<object?, Task>? BeforeWriteAsync { get; set; }

    public async Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        CancellationToken ct = default)
    {
        if (BeforeWriteAsync is not null)
            await BeforeWriteAsync(payload);
        Written.Add((aggregateType, aggregateId, eventType, payload));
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

    public Task QuarantineAsync(Guid id, string reason, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<long> GetBacklogCountAsync(CancellationToken ct = default)
        => Task.FromResult(0L);
}

/// <summary>
/// Stub <see cref="IEventTransactionProbe"/> — Booking module giữ order nên Catalog
/// không tự biết sự kiện đã có giao dịch hay chưa. Test điều khiển câu trả lời và có
/// thể bắt probe ném để kiểm tra nhánh fail-closed.
/// </summary>
public sealed class StubEventTransactionProbe : IEventTransactionProbe
{
    /// <summary>Câu trả lời mặc định: sự kiện chưa có giao dịch nào.</summary>
    public bool HasTransactions { get; set; }

    /// <summary>Khi khác null, probe ném lỗi này thay vì trả lời (mô phỏng Booking DB không đọc được).</summary>
    public Exception? Throw { get; set; }

    private readonly List<IReadOnlyCollection<Guid>> _calls = new();

    /// <summary>Các lần handler hỏi probe, theo thứ tự — assert được probe có thực sự được gọi.</summary>
    public IReadOnlyList<IReadOnlyCollection<Guid>> Calls => _calls;

    public Task<bool> HasTransactionsAsync(
        IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default)
    {
        _calls.Add(showIds.ToArray());
        return Throw is not null
            ? Task.FromException<bool>(Throw)
            : Task.FromResult(HasTransactions);
    }
}

public sealed class StubEventPaymentCurrencySupport(params string[] supportedCurrencies) : IEventPaymentCurrencySupport
{
    private readonly HashSet<string> _supportedCurrencies = supportedCurrencies.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static StubEventPaymentCurrencySupport All { get; } = new(
        CurrencyCatalog.Supported.Select(currency => currency.Code).ToArray());

    public bool SupportsCurrency(string currency) =>
        !string.IsNullOrWhiteSpace(currency) && _supportedCurrencies.Contains(currency.Trim());
}

/// <summary>Bộ phụ thuộc dùng chung cho integration tests của Catalog.</summary>
public sealed class CatalogTestHarness
{
    public string DatabaseName { get; }
    public ICatalogRepository Repository { get; }
    public StubMediaReader Media { get; } = new();
    public StubMapVersionReader MapVersions { get; } = new();
    public FakeOutboxRepository Outbox { get; } = new();
    public InMemoryAuditLogService Audit { get; } = new();
    public StubEventTransactionProbe TransactionProbe { get; } = new();
    public IEventPaymentCurrencySupport CurrencySupport { get; set; } = StubEventPaymentCurrencySupport.All;
    public CatalogOptions Options { get; set; } = new() { AutoApproveEvents = true };

    public CatalogTestHarness(string databaseName, ICatalogRepository repository)
    {
        DatabaseName = databaseName;
        Repository = repository;
    }

    /// <summary>Một banner media hợp lệ đã sẵn sàng.</summary>
    public Guid Banner() => Media.AddReadyBanner();
}

/// <summary>
/// Đồng hồ hệ thống cho test. `OrganizerEventQueries` cần một `IDateTimeProvider` vì tab
/// `upcoming`/`past` phụ thuộc thời gian; test nào cần "bây giờ" cố định thì dùng
/// `FixedTime` riêng (xem ShowStatusWorkerTests).
/// </summary>
public sealed class SystemTime : Ticketing.Core.Abstractions.IDateTimeProvider
{
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTimeOffset UtcNowOffset => DateTimeOffset.UtcNow;
}
