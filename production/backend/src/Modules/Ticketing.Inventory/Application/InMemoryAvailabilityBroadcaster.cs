using System.Collections.Concurrent;
using System.Threading.Channels;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Broadcaster in-memory theo instance — tra cứu danh sách SSE connection đang mở theo ShowId
/// và ghi payload vào channel của từng subscriber. Singleton (bắt buộc — sống xuyên suốt
/// nhiều request/connection; nếu Scoped, mỗi request có broadcaster riêng → SSE không bao giờ
/// nhận được message — lỗi lifetime spec §6 đã cảnh báo).
/// </summary>
public interface IAvailabilityBroadcaster
{
    ChannelReader<AvailabilityChangedPayload> Subscribe(Guid showId);
    void Unsubscribe(Guid showId, ChannelReader<AvailabilityChangedPayload> reader);
    void Broadcast(IReadOnlyList<AvailabilityChangedPayload> payloads);
}

/// <summary>
/// Một subscription — giữ cả reader (cho SSE endpoint) và writer (cho Broadcast).
/// Dùng reference equality làm key (class default) — mỗi subscription là duy nhất.
/// </summary>
public sealed class AvailabilitySubscription
{
    private readonly Channel<AvailabilityChangedPayload> _channel = Channel.CreateUnbounded<AvailabilityChangedPayload>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ChannelReader<AvailabilityChangedPayload> Reader => _channel.Reader;
    public ChannelWriter<AvailabilityChangedPayload> Writer => _channel.Writer;
}

public sealed class InMemoryAvailabilityBroadcaster : IAvailabilityBroadcaster
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<AvailabilitySubscription, byte>>
        _subscribers = new();

    public ChannelReader<AvailabilityChangedPayload> Subscribe(Guid showId)
    {
        var sub = new AvailabilitySubscription();
        var subs = _subscribers.GetOrAdd(showId, _ => new());
        subs[sub] = 0;
        return sub.Reader;
    }

    public void Unsubscribe(Guid showId, ChannelReader<AvailabilityChangedPayload> reader)
    {
        if (_subscribers.TryGetValue(showId, out var subs))
        {
            var match = subs.Keys.FirstOrDefault(s => s.Reader == reader);
            if (match is not null)
            {
                subs.TryRemove(match, out _);
                match.Writer.TryComplete();
                if (subs.IsEmpty)
                {
                    _subscribers.TryRemove(showId, out _);
                }
            }
        }
    }

    public void Broadcast(IReadOnlyList<AvailabilityChangedPayload> payloads)
    {
        foreach (var group in payloads.GroupBy(p => p.ShowId))
        {
            if (!_subscribers.TryGetValue(group.Key, out var subs))
                continue;

            foreach (var sub in subs.Keys)
            {
                foreach (var payload in group)
                {
                    sub.Writer.TryWrite(payload);
                }
            }
        }
    }
}
