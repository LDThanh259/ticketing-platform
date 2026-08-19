using System.Collections.Concurrent;

namespace Ticketing.Infrastructure.Caching;

public sealed class MemoryKeyedLockProvider : IKeyedLockProvider
{
    private readonly ConcurrentDictionary<string, Entry> _locks = new();
    private readonly object _syncRoot = new();

    private sealed class Entry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount;
    }

    public int ActiveKeyCount
    {
        get
        {
            lock (_syncRoot)
            {
                return _locks.Count;
            }
        }
    }

    public async ValueTask<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default)
    {
        Entry entry;
        lock (_syncRoot)
        {
            entry = _locks.GetOrAdd(key, _ => new Entry());
            entry.RefCount++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(ct);
        }
        catch
        {
            ReleaseEntry(key, entry, decrementLock: false);
            throw;
        }

        return new LockLease(this, key, entry);
    }

    private void ReleaseEntry(string key, Entry entry, bool decrementLock)
    {
        lock (_syncRoot)
        {
            if (decrementLock)
            {
                entry.Semaphore.Release();
            }
            entry.RefCount--;
            if (entry.RefCount == 0)
            {
                _locks.TryRemove(key, out _);
            }
        }
    }

    private sealed class LockLease : IAsyncDisposable
    {
        private MemoryKeyedLockProvider? _provider;
        private readonly string _key;
        private readonly Entry _entry;

        public LockLease(MemoryKeyedLockProvider provider, string key, Entry entry)
        {
            _provider = provider;
            _key = key;
            _entry = entry;
        }

        public ValueTask DisposeAsync()
        {
            var provider = Interlocked.Exchange(ref _provider, null);
            if (provider != null)
            {
                provider.ReleaseEntry(_key, _entry, decrementLock: true);
            }
            return ValueTask.CompletedTask;
        }
    }
}
