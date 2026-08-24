using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Api.Hubs;
using Ticketing.Inventory.Realtime;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Fakes dùng chung cho unit/integration test của availability realtime
/// (SignalR publisher, AvailabilityHub, InventoryNotifyListener).
/// Không dùng thư viện mock — hand-rolled theo pattern TestFakes của repo.
/// </summary>
public static class AvailabilityRealtimeTestFakes
{
    /// <summary>Checker show luôn trả kết quả cấu hình sẵn.</summary>
    public sealed class FixedShowAccessibility(bool result) : IShowAccessibilityChecker
    {
        public List<Guid> AskedShows { get; } = [];

        public Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default)
        {
            AskedShows.Add(showId);
            return Task.FromResult(result);
        }
    }

    /// <summary>Quản lý group in-memory: groupName → set connectionId.</summary>
    public sealed class FakeGroupManager : IGroupManager
    {
        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _groups = new();

        public IReadOnlyCollection<string> ConnectionsOf(string groupName) =>
            _groups.TryGetValue(groupName, out var connections)
                ? [.. connections.Keys]
                : [];

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            _groups.GetOrAdd(groupName, _ => new())[connectionId] = 0;
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            if (_groups.TryGetValue(groupName, out var connections))
            {
                connections.TryRemove(connectionId, out _);
            }

            return Task.CompletedTask;
        }

        public Task SendAsync(string groupName, object[] arguments, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    /// <summary>HubCallerContext tối thiểu cho unit test hub (abstract class — override).</summary>
    public sealed class FakeHubCallerContext(string connectionId, bool authenticated = true) : HubCallerContext
    {
        public override string ConnectionId { get; } = connectionId;

        public override string? UserIdentifier => authenticated ? "00000000-0000-0000-0000-000000000001" : null;

        public override ClaimsPrincipal? User => authenticated
            ? new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", "00000000-0000-0000-0000-000000000001")], "TestAuth"))
            : null;

        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();

        public override IFeatureCollection Features { get; } = new FeatureCollection();

        public override CancellationToken ConnectionAborted => default;

        public override void Abort()
        {
        }
    }

    /// <summary>
    /// Ghi nhận event client nhận được theo group. Group(name) trả TaggedClient riêng
    /// cho từng group để assert đúng đích gửi.
    /// </summary>
    public sealed class TaggedClient(string groupName) : IAvailabilityHubClient
    {
        public string GroupName { get; } = groupName;
        public List<AvailabilityChangedBatchMessage> Batches { get; } = [];
        public List<AvailabilityChangedMessage> Singles { get; } = [];
        public Exception? ThrowOnSend { get; set; }

        public Task AvailabilityChanged(AvailabilityChangedMessage message)
        {
            if (ThrowOnSend is not null) throw ThrowOnSend;
            lock (Singles) { Singles.Add(message); }
            return Task.CompletedTask;
        }

        public Task AvailabilityBatch(AvailabilityChangedBatchMessage message)
        {
            if (ThrowOnSend is not null) throw ThrowOnSend;
            lock (Batches) { Batches.Add(message); }
            return Task.CompletedTask;
        }
    }

    /// <summary>IHubClients&lt;IAvailabilityHubClient&gt; ghi nhận mọi lời gọi Group(...).</summary>
    public sealed class FakeAvailabilityHubClients : IHubClients<IAvailabilityHubClient>
    {
        private readonly object _gate = new();

        public ConcurrentDictionary<string, TaggedClient> GroupClients { get; } = new();

        public TaggedClient AnyClient { get; } = new("(any)");

        public TaggedClient GroupOrAdd(string groupName) =>
            GroupClients.GetOrAdd(groupName, name => new TaggedClient(name));

        public IAvailabilityHubClient All => AnyClient;

        public IAvailabilityHubClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => AnyClient;

        public IAvailabilityHubClient Client(string connectionId) => AnyClient;

        public IAvailabilityHubClient Clients(IReadOnlyList<string> connectionIds) => AnyClient;

        public IAvailabilityHubClient Group(string groupName) => GroupOrAdd(groupName);

        public IAvailabilityHubClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
            GroupOrAdd(groupName);

        public IAvailabilityHubClient Groups(IReadOnlyList<string> groupNames)
        {
            lock (_gate)
            {
                foreach (var name in groupNames)
                {
                    GroupOrAdd(name);
                }
            }

            return AnyClient;
        }

        public IAvailabilityHubClient User(string userId) => AnyClient;

        public IAvailabilityHubClient Users(IReadOnlyList<string> userIds) => AnyClient;
    }

    /// <summary>IHubContext fake trả clients giả.</summary>
    public sealed class FakeHubContext(FakeAvailabilityHubClients clients)
        : IHubContext<AvailabilityHub, IAvailabilityHubClient>
    {
        public IHubClients<IAvailabilityHubClient> Clients { get; } = clients;

        public IGroupManager Groups { get; } = new FakeGroupManager();
    }

    /// <summary>IHubContext luôn ném lỗi khi gửi — kiểm tra best-effort của publisher.</summary>
    public sealed class ThrowingHubContext : IHubContext<AvailabilityHub, IAvailabilityHubClient>
    {
        private sealed class ThrowingClients : IHubClients<IAvailabilityHubClient>
        {
            public IAvailabilityHubClient All => throw new InvalidOperationException("simulated send failure");

            public IAvailabilityHubClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw Failing();

            public IAvailabilityHubClient Client(string connectionId) => throw Failing();

            public IAvailabilityHubClient Clients(IReadOnlyList<string> connectionIds) => throw Failing();

            public IAvailabilityHubClient Group(string groupName) => throw Failing();

            public IAvailabilityHubClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
                throw Failing();

            public IAvailabilityHubClient Groups(IReadOnlyList<string> groupNames) => throw Failing();

            public IAvailabilityHubClient User(string userId) => throw Failing();

            public IAvailabilityHubClient Users(IReadOnlyList<string> userIds) => throw Failing();

            private static InvalidOperationException Failing() => new("simulated send failure");
        }

        public IHubClients<IAvailabilityHubClient> Clients { get; } = new ThrowingClients();

        public IGroupManager Groups { get; } = new FakeGroupManager();
    }

    /// <summary>
    /// Publisher ghi nhận mọi batch — dùng thay broadcaster trong integration test NOTIFY,
    /// và làm "instance B" trong test đa instance.
    /// </summary>
    public sealed class RecordingAvailabilityPublisher : IAvailabilityRealtimePublisher
    {
        private readonly List<AvailabilityChangedPayload> _published = [];

        private int _callCount;

        public object Lock { get; } = new();

        public int CallCount => _callCount;

        public IReadOnlyList<AvailabilityChangedPayload> Snapshot
        {
            get
            {
                lock (Lock)
                {
                    return [.. _published];
                }
            }
        }

        public Task PublishAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            lock (Lock)
            {
                _published.AddRange(changes);
            }

            return Task.CompletedTask;
        }

        /// <summary>Chờ đến khi predicate thỏa trên danh sách đã publish (polling).</summary>
        public async Task<IReadOnlyList<AvailabilityChangedPayload>> WaitForAsync(
            Func<IReadOnlyList<AvailabilityChangedPayload>, bool> predicate, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                var snapshot = Snapshot;
                if (predicate(snapshot))
                {
                    return snapshot;
                }

                await Task.Delay(50);
            }

            throw new TimeoutException("Availability payload was not published within the allotted time.");
        }
    }
}
