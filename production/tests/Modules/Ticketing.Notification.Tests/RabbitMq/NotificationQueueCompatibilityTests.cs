using RabbitMQ.Client;
using Ticketing.Infrastructure.RabbitMq;
using Xunit;

namespace Ticketing.Notification.Tests.RabbitMq;

public sealed class NotificationQueueCompatibilityTests
{
    [Fact]
    public async Task LegacyGenericQueueWithoutArguments_CanBeRedeclared()
    {
        var connectionString = Environment.GetEnvironmentVariable("TEST_RABBITMQ");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var factory = new ConnectionFactory { Uri = new Uri(connectionString) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        await channel.QueueDeclareAsync(
            queue: NotificationQueues.GenericRequest,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null);

        await NotificationQueues.DeclareGenericRequestQueuesAsync(channel);
    }
}
