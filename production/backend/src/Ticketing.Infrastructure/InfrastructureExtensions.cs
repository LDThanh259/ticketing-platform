using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Health;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Infrastructure.Services;
using Ticketing.Infrastructure.Caching;
using Ticketing.Infrastructure.RateLimiting;
using StackExchange.Redis;

namespace Ticketing.Infrastructure;

public static class InfrastructureExtensions
{
    /// <summary>
    /// Registers all cross-cutting infrastructure services:
    ///   - Core Abstractions: ICurrentUserContext, IDateTimeProvider
    ///   - Outbox (IOutboxRepository, IOutboxPublisher)
    ///   - Inbox (IInboxRepository)
    ///   - Health checks (PostgresReadinessCheck)
    ///   - RabbitMQ (IRabbitMqConnectionFactory, IRabbitMqMessagePublisher) — dùng chung cho modules
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // HttpContext accessor for user context
        services.AddHttpContextAccessor();

        // Core Abstractions implementations
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddScoped<ICurrentUserContext, HttpCurrentUserContext>();
        services.AddSingleton<IFeatureFlags, ConfigurationFeatureFlags>();

        var postgresConnection = configuration.GetConnectionString("Postgres");

        // Outbox
        if (string.IsNullOrWhiteSpace(postgresConnection))
        {
            services.AddSingleton<IOutboxRepository, InMemoryOutboxRepository>();
            services.AddSingleton<IInboxRepository, InMemoryInboxRepository>();
        }
        else
        {
            services.AddSingleton<IOutboxRepository, PostgresOutboxRepository>();
            services.AddSingleton<IInboxRepository, PostgresInboxRepository>();
        }

        services.AddSingleton<IOutboxPublisher, RoutingOutboxPublisher>();
        services.AddHostedService<OutboxRetentionWorker>();

        // Cross-module transaction (ADR-006): shared NpgsqlConnection + transaction
        services.AddScoped<ICrossModuleUnitOfWork, CrossModuleUnitOfWork>();

        // RabbitMQ (reusable across modules)
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.AddSingleton<IRabbitMqConnectionFactory, RabbitMqConnectionFactory>();
        services.AddSingleton<IRabbitMqMessagePublisher, RabbitMqMessagePublisher>();

        // Memory cache & Infrastructure primitives
        services.AddMemoryCache();
        services.AddSingleton<IKeyedLockProvider, MemoryKeyedLockProvider>();
        services.AddSingleton<IMemoryCacheStore, MemoryCacheStore>();
        var cacheProvider = configuration.GetValue<string>("Cache:Provider") ?? "Memory";
        if (cacheProvider.Equals("Redis", StringComparison.OrdinalIgnoreCase))
        {
            var redisConnection = configuration["Cache:Redis:Configuration"];
            if (string.IsNullOrWhiteSpace(redisConnection))
                throw new InvalidOperationException("Cache:Redis:Configuration is required when Cache:Provider is Redis.");
            var redisOptions = ConfigurationOptions.Parse(redisConnection);
            redisOptions.Password = configuration["Cache:Redis:Password"] ?? redisOptions.Password;
            redisOptions.AbortOnConnectFail = false;
            redisOptions.ConnectRetry = 0;
            redisOptions.ConnectTimeout = 1000;
            redisOptions.AsyncTimeout = 1000;
            redisOptions.BacklogPolicy = BacklogPolicy.FailFast;
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisOptions));
            services.AddSingleton<ICacheStore>(sp => new RedisCacheStore(
                sp.GetRequiredService<IConnectionMultiplexer>(), sp.GetRequiredService<ILogger<RedisCacheStore>>(),
                configuration["Cache:Redis:KeyPrefix"] ?? "ticketing:cache:"));
        }
        else if (cacheProvider.Equals("Memory", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<ICacheStore>(sp => sp.GetRequiredService<IMemoryCacheStore>());
        else
            throw new InvalidOperationException("Cache:Provider must be Memory or Redis.");
        services.AddSingleton<IFixedWindowRateLimiter, MemoryFixedWindowRateLimiter>();
        services.AddSingleton<ITemporaryBlockStore, MemoryTemporaryBlockStore>();

        // Health
        services.AddHealthChecks()
            .AddCheck<PostgresReadinessCheck>("postgres-config-ready", tags: ["readiness"]);

        return services;
    }
}

