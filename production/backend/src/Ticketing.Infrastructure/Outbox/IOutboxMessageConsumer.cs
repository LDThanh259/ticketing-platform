using Microsoft.Extensions.DependencyInjection;

namespace Ticketing.Infrastructure.Outbox;

/// <summary>
/// Consumer cho một outbox message — module implement interface này để đăng ký
/// xử lý event type tương ứng. Đăng ký qua DI; RoutingOutboxPublisher resolve
/// tất cả consumer và dispatch message theo EventType.
/// </summary>
public interface IOutboxMessageConsumer
{
    /// <summary>Event type mà consumer này xử lý (vd "catalog.event.published").</summary>
    string EventType { get; }

    /// <summary>
    /// Tên consumer unique làm khóa inbox dedup (vd "inventory:event-published").
    /// Nhiều consumer có thể cùng EventType nhưng phải khác ConsumerName.
    /// </summary>
    string ConsumerName { get; }

    /// <summary>Xử lý message. Idempotency được đảm bảo bởi publisher qua inbox (ConsumerName, messageId).</summary>
    Task HandleAsync(OutboxMessage message, CancellationToken ct);
}

/// <summary>Constructor-free metadata used to validate the registered routing table at startup.</summary>
public sealed record OutboxConsumerRegistration(string EventType);

public static class OutboxConsumerServiceCollectionExtensions
{
    public static IServiceCollection AddOutboxConsumer<TConsumer>(
        this IServiceCollection services, string eventType)
        where TConsumer : class, IOutboxMessageConsumer
    {
        services.AddScoped<IOutboxMessageConsumer, TConsumer>();
        services.AddSingleton(new OutboxConsumerRegistration(eventType));
        return services;
    }

    public static IServiceCollection AddOutboxConsumer(
        this IServiceCollection services,
        string eventType,
        Func<IServiceProvider, IOutboxMessageConsumer> factory)
    {
        services.AddScoped<IOutboxMessageConsumer>(factory);
        services.AddSingleton(new OutboxConsumerRegistration(eventType));
        return services;
    }
}
