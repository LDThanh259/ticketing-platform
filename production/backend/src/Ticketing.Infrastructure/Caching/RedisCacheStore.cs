using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StackExchange.Redis;

namespace Ticketing.Infrastructure.Caching;

/// <summary>Rebuildable cache only. Redis failures become misses; factory/DB failures propagate.</summary>
public sealed class RedisCacheStore(
    IConnectionMultiplexer connection,
    ILogger<RedisCacheStore> logger,
    string prefix = "ticketing:cache:") : ICacheStore
{
    public const string MeterName = "Ticketing.Infrastructure.Cache";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Hits = Meter.CreateCounter<long>("cache_hit_total");
    private static readonly Counter<long> Misses = Meter.CreateCounter<long>("cache_miss_total");
    private static readonly Counter<long> Errors = Meter.CreateCounter<long>("cache_redis_error_total");
    private static readonly Counter<long> Fallbacks = Meter.CreateCounter<long>("cache_fallback_total");
    // Permission snapshots contain ValueTuple fields. Keep their values on a JSON round trip.
    private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true };
    private readonly IDatabase _db = connection.GetDatabase();
    private long _lastErrorLog;

    // Random tag generations fail closed on expiration/eviction. No sets of historical keys.
    // Both scripts execute atomically on the standalone Redis used by Compose.
    private const string SetScript = """
        local entry = cjson.decode(ARGV[1])
        if entry.absolute > 0 then
            local now = redis.call('TIME')
            entry.absolute = entry.absolute + now[1] * 1000 + math.floor(now[2] / 1000)
        end
        entry.tags = {}
        for i = 2, #KEYS do
            local token = redis.call('GET', KEYS[i])
            if not token then
                token = ARGV[i + 2]
                redis.call('SET', KEYS[i], token, 'PX', ARGV[2])
            elseif redis.call('PTTL', KEYS[i]) < tonumber(ARGV[2]) then
                redis.call('PEXPIRE', KEYS[i], ARGV[2])
            end
            entry.tags[KEYS[i]] = token
        end
        redis.call('SET', KEYS[1], cjson.encode(entry), 'PX', ARGV[3])
        return 1
        """;

    private const string GetScript = """
        local raw = redis.call('GET', KEYS[1])
        if not raw then return nil end
        local entry = cjson.decode(raw)
        for key, token in pairs(entry.tags) do
            if redis.call('GET', key) ~= token then
                redis.call('DEL', KEYS[1])
                return nil
            end
        end
        if entry.sliding > 0 then
            local now = redis.call('TIME')
            local remaining = entry.absolute > 0 and entry.absolute - (now[1] * 1000 + math.floor(now[2] / 1000)) or entry.sliding
            local ttl = math.min(entry.sliding, remaining)
            if ttl <= 0 then redis.call('DEL', KEYS[1]); return nil end
            redis.call('PEXPIRE', KEYS[1], ttl)
            for key, token in pairs(entry.tags) do
                if redis.call('PTTL', key) < ttl then redis.call('PEXPIRE', key, ttl) end
            end
        end
        return entry.json
        """;

    public async ValueTask<T?> GetAsync<T>(string key, CancellationToken ct = default)
        => (await ReadAsync<T>(key, ct)).Value;

    private async ValueTask<(bool Found, T? Value)> ReadAsync<T>(string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var result = await _db.ScriptEvaluateAsync(GetScript, [EntryKey(key)]).WaitAsync(ct);
            if (!result.IsNull)
            {
                var value = JsonSerializer.Deserialize<T>((string)result!, JsonOptions);
                Hits.Add(1);
                return (true, value);
            }
        }
        catch (RedisException ex) { OnError(ex, "get"); }
        catch (JsonException ex)
        {
            // An incompatible entry is rebuildable, just like a miss after a deployment.
            logger.LogWarning(ex, "Cached value could not be deserialized; rebuilding from source.");
        }
        Misses.Add(1);
        return (false, default);
    }

    public async ValueTask SetAsync<T>(string key, T value, CacheEntryOptions options, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var absolute = options.AbsoluteExpirationRelativeToNow;
        var sliding = options.SlidingExpiration;
        if (absolute <= TimeSpan.Zero || sliding <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "Cache expiration must be positive.");
        // Entries without explicit expiration still expire; there is no persistent cache data.
        var lifetime = absolute ?? sliding ?? TimeSpan.FromSeconds(120);
        var ttl = sliding is { } window && window < lifetime ? window : lifetime;
        var tags = options.Tags?.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().ToArray() ?? [];
        RedisKey[] keys = [EntryKey(key), .. tags.Select(t => (RedisKey)TagKey(t))];
        var envelope = JsonSerializer.Serialize(new
        {
            json = JsonSerializer.Serialize(value, JsonOptions),
            absolute = absolute is { } expiration ? Milliseconds(expiration) : 0,
            sliding = sliding is { } s ? (long)s.TotalMilliseconds : 0
        });
        // Arguments 1/2/3 are envelope, tag lifetime, entry TTL; remaining arguments are tokens.
        RedisValue[] args = [envelope, Milliseconds(lifetime), Milliseconds(ttl), .. tags.Select(_ => (RedisValue)Guid.NewGuid().ToString("n"))];
        try { await _db.ScriptEvaluateAsync(SetScript, keys, args).WaitAsync(ct); }
        catch (RedisException ex) { OnError(ex, "set"); }
    }

    public async ValueTask<T> GetOrCreateAsync<T>(string key,
        Func<CancellationToken, Task<(T Value, CacheEntryOptions Options)>> factory, CancellationToken ct = default)
    {
        var cached = await ReadAsync<T>(key, ct);
        if (cached.Found) return cached.Value!;
        // Keep source reads outside Redis error handling: database errors must never be swallowed.
        var (value, options) = await factory(ct);
        await SetAsync(key, value, options, ct);
        return value;
    }

    public ValueTask RemoveAsync(string key, CancellationToken ct = default) => DeleteAsync(EntryKey(key), ct);
    public ValueTask RemoveByTagAsync(string tag, CancellationToken ct = default) => DeleteAsync(TagKey(tag), ct);

    private async ValueTask DeleteAsync(string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try { await _db.KeyDeleteAsync(key).WaitAsync(ct); }
        catch (RedisException ex) { OnError(ex, "invalidate"); }
    }

    private void OnError(RedisException exception, string operation)
    {
        Errors.Add(1, new KeyValuePair<string, object?>("operation", operation));
        Fallbacks.Add(1, new KeyValuePair<string, object?>("operation", operation));
        var now = Environment.TickCount64;
        var previous = Interlocked.Read(ref _lastErrorLog);
        if (now - previous > 30_000 && Interlocked.CompareExchange(ref _lastErrorLog, now, previous) == previous)
            logger.LogWarning("Redis cache {Operation} failed ({ErrorType}); bypassing cache and using authoritative source reads.",
                operation, exception.GetType().Name);
    }

    private string EntryKey(string key) => prefix + "entry:" + key;
    private string TagKey(string tag) => prefix + "tag:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tag)));
    private static long Milliseconds(TimeSpan time) => Math.Max(1, (long)time.TotalMilliseconds);
}
