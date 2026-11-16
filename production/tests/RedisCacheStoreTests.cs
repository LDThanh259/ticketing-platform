using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Caching;
using Ticketing.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class RedisFactAttribute : FactAttribute
{
    public RedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_REDIS")))
            Skip = "Set TEST_REDIS to a local test Redis endpoint.";
    }
}

public sealed class RedisCacheStoreTests : IAsyncLifetime
{
    private ConnectionMultiplexer _first = null!, _second = null!;
    private RedisCacheStore _a = null!, _b = null!;
    private readonly string _prefix = $"cache-test:{Guid.NewGuid():N}:";

    public async Task InitializeAsync()
    {
        var endpoint = Environment.GetEnvironmentVariable("TEST_REDIS");
        if (string.IsNullOrWhiteSpace(endpoint)) return;
        _first = await ConnectionMultiplexer.ConnectAsync(endpoint);
        _second = await ConnectionMultiplexer.ConnectAsync(endpoint);
        _a = new(_first, NullLogger<RedisCacheStore>.Instance, _prefix);
        _b = new(_second, NullLogger<RedisCacheStore>.Instance, _prefix);
    }

    public async Task DisposeAsync()
    {
        if (_first is not null) await _first.DisposeAsync();
        if (_second is not null) await _second.DisposeAsync();
    }

    [RedisFact]
    public async Task SharedGetSetRemove_PreservesNullValuesAndTupleFields()
    {
        var options = new CacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5) };
        var roleId = Guid.NewGuid();
        await _a.SetAsync("roles", new List<(Guid RoleId, int Version)> { (roleId, 7) }, options);
        Assert.Equal((roleId, 7), Assert.Single((await _b.GetAsync<List<(Guid RoleId, int Version)>>("roles"))!));
        await _b.RemoveAsync("roles");
        Assert.Null(await _a.GetAsync<List<(Guid, int)>>("roles"));
        await _a.SetAsync<string?>("null", null, options);
        Assert.Null(await _b.GetOrCreateAsync<string?>("null", _ => throw new Exception("Must use cached null")));
        await _a.SetAsync("zero", 0, options);
        Assert.Equal(0, await _b.GetOrCreateAsync<int>("zero", _ => throw new Exception("Must use cached zero")));
        Assert.Equal("created", await _b.GetOrCreateAsync("new", _ => Task.FromResult(("created", options))));
    }

    [RedisFact]
    public async Task AbsoluteAndSlidingExpiration_ExpireAcrossClients()
    {
        await _a.SetAsync("ttl", "short", new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(100) });
        await Task.Delay(250);
        Assert.Null(await _b.GetAsync<string>("ttl"));
        await _a.SetAsync("sliding", "active", new()
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2),
            SlidingExpiration = TimeSpan.FromSeconds(30), Tags = ["sliding-tag"]
        });
        // Shorten the remaining TTL explicitly instead of depending on subsecond
        // scheduling while the full suite starts many API hosts in parallel.
        var db = _first.GetDatabase();
        await db.KeyExpireAsync(_prefix + "entry:sliding", TimeSpan.FromSeconds(10));
        Assert.Equal("active", await _b.GetAsync<string>("sliding"));
        Assert.InRange((await db.KeyTimeToLiveAsync(_prefix + "entry:sliding"))!.Value.TotalSeconds, 15, 30);
        await db.KeyExpireAsync(_prefix + "entry:sliding", TimeSpan.FromMilliseconds(100));
        await Task.Delay(250);
        Assert.Null(await _a.GetAsync<string>("sliding"));
        await _a.SetAsync("absolute-cap", "value", new()
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(20),
            SlidingExpiration = TimeSpan.FromMinutes(1)
        });
        Assert.Equal("value", await _b.GetAsync<string>("absolute-cap"));
        Assert.InRange((await db.KeyTimeToLiveAsync(_prefix + "entry:absolute-cap"))!.Value.TotalSeconds, 1, 20);
        await _a.SetAsync("default-ttl", "value", new());
        Assert.InRange((await _first.GetDatabase().KeyTimeToLiveAsync(_prefix + "entry:default-ttl"))!.Value.TotalSeconds, 1, 120);
    }

    [RedisFact]
    public async Task TagInvalidation_IsSharedAndMarkersExpireWithoutResurrection()
    {
        var options = new CacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(3), Tags = ["user", "scope"] };
        await _a.SetAsync("one", "old", options);
        await _b.SetAsync("two", "old", options);
        await _b.RemoveByTagAsync("user");
        await _a.SetAsync("three", "new", options);
        Assert.Null(await _b.GetAsync<string>("one"));
        Assert.Null(await _a.GetAsync<string>("two"));
        Assert.Equal("new", await _b.GetAsync<string>("three"));
        var server = _first.GetServer(_first.GetEndPoints()[0]);
        foreach (var key in server.Keys(pattern: _prefix + "tag:*"))
            Assert.InRange((await _first.GetDatabase().KeyTimeToLiveAsync(key))!.Value.TotalSeconds, 0.001, 3);
        await _a.RemoveByTagAsync("scope"); // Also simulates loss of a tag marker to eviction.
        Assert.Null(await _b.GetAsync<string>("three"));
    }

    [RedisFact]
    public async Task PermissionChanges_AreVisibleAcrossInstances_EvenWhenInvalidationWasLost()
    {
        var store = new InMemoryRbacStore();
        var user = Guid.NewGuid();
        store.KnownUsers[user] = 0;
        var roles = new InMemoryRoleService(store);
        var permissions = new InMemoryPermissionService(store);
        var assignments = new InMemoryUserRoleService(store);
        // No cache hook: simulates an invalidation lost during a Redis outage.
        var overrides = new InMemoryUserPermissionService(store);
        var first = new TwoLayerPermissionCache(roles, assignments, overrides, new TicketingIdentityOptions(), _a, new MemoryKeyedLockProvider());
        var second = new TwoLayerPermissionCache(roles, assignments, overrides, new TicketingIdentityOptions(), _b, new MemoryKeyedLockProvider());
        var permission = await permissions.CreateAsync(new("test.read", "test", "global"));
        var role = await roles.CreateAsync(new("test-role", null, "global"));
        await roles.AddPermissionAsync(role.Id, permission.Id);
        await assignments.AssignAsync(user, role.Id, null, null);
        Assert.Contains("test.read", (await first.GetUserPermissionSetAsync(user, null)).Effects.Keys);
        Assert.Contains("test.read", (await second.GetUserPermissionSetAsync(user, null)).Effects.Keys);
        await roles.RemovePermissionAsync(role.Id, permission.Id);
        Assert.Empty((await second.GetUserPermissionSetAsync(user, null)).Effects);
        await overrides.AssignAsync(user, permission.Id, null, "allow", null);
        Assert.Contains("test.read", (await first.GetUserPermissionSetAsync(user, null)).Effects.Keys);
        await overrides.RemoveAsync(user, permission.Id, null);
        Assert.Empty((await second.GetUserPermissionSetAsync(user, null)).Effects);
    }
}

public sealed class RedisFailureTests
{
    [Fact]
    public async Task Registration_RequiresRedisConfiguration_AndKeepsRedisAdapterDuringOutage()
    {
        var missing = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Cache:Provider"] = "Redis" }).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInfrastructure(missing));
        var configured = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Cache:Provider"] = "Redis", ["Cache:Redis:Configuration"] = "127.0.0.1:1" }).Build();
        await using var services = new ServiceCollection().AddLogging().AddInfrastructure(configured).BuildServiceProvider();
        var cache = services.GetRequiredService<ICacheStore>();
        Assert.IsType<RedisCacheStore>(cache);
        Assert.Equal("source", await cache.GetOrCreateAsync("outage", _ => Task.FromResult(("source", new CacheEntryOptions()))));
    }

    [Fact]
    public async Task UnavailableRedis_ReadsSource_AndDoesNotSwallowDatabaseErrors()
    {
        var options = ConfigurationOptions.Parse("127.0.0.1:1");
        options.AbortOnConnectFail = false;
        options.ConnectRetry = 0;
        options.ConnectTimeout = 50;
        options.AsyncTimeout = 50;
        options.BacklogPolicy = BacklogPolicy.FailFast;
        await using var connection = await ConnectionMultiplexer.ConnectAsync(options);
        var cache = new RedisCacheStore(connection, NullLogger<RedisCacheStore>.Instance);
        Assert.Equal("source", await cache.GetOrCreateAsync("missing", _ => Task.FromResult(("source", new CacheEntryOptions()))));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await cache.GetOrCreateAsync<string>("database-error", _ => throw new InvalidOperationException("database unavailable")));
        var store = new InMemoryRbacStore();
        var permissionCache = new TwoLayerPermissionCache(new InMemoryRoleService(store), new UnavailableUserRoles(),
            new InMemoryUserPermissionService(store), new TicketingIdentityOptions(), cache, new MemoryKeyedLockProvider());
        await Assert.ThrowsAsync<InvalidOperationException>(() => permissionCache.GetUserPermissionSetAsync(Guid.NewGuid(), null));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cache.GetAsync<string>("key", cancelled.Token));
    }

    private sealed class UnavailableUserRoles : IUserRoleService
    {
        public Task<IReadOnlyList<UserRoleAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("database unavailable");
        public Task AssignAsync(Guid userId, Guid roleId, Guid? orgId, Guid? assignedBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemoveAsync(Guid userId, Guid roleId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> GetRoleIdsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
