using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Api;

public static class OutboxConsumerRegistrationValidator
{
    public static IReadOnlyList<string> Validate(
        IEnumerable<string> emittedEventTypes,
        IEnumerable<string> registeredEventTypes,
        bool isDevelopment,
        ILogger logger)
    {
        var registered = registeredEventTypes.ToHashSet(StringComparer.Ordinal);
        var missingConsumers = emittedEventTypes
            .Distinct(StringComparer.Ordinal)
            .Where(eventType => !registered.Contains(eventType))
            .ToArray();
        if (missingConsumers.Length == 0) return missingConsumers;

        var message = $"No outbox consumer is registered for emitted event type(s): {string.Join(", ", missingConsumers)}.";
        if (!isDevelopment) throw new InvalidOperationException(message);

        logger.LogWarning("{ValidationMessage}", message);
        return missingConsumers;
    }
}
