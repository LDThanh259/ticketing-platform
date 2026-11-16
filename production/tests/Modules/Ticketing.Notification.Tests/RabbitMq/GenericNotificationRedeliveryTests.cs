using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Infrastructure.RabbitMq.Messages;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Tests.Fakes;
using Ticketing.Notification.Workers;
using Xunit;

namespace Ticketing.Notification.Tests.RabbitMq;

public sealed class GenericNotificationRedeliveryTests
{
    private sealed class BrokerFactAttribute : FactAttribute
    {
        public BrokerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_RABBITMQ")))
                Skip = "Set TEST_RABBITMQ to an isolated local test broker.";
        }
    }

    [BrokerFact]
    public async Task SameMessageDeliveredTwice_IsAcknowledgedWithoutRepeatingDurableNotificationOrEmail()
    {
        await using var connection = await new ConnectionFactory
            { Uri = new Uri(Environment.GetEnvironmentVariable("TEST_RABBITMQ")!) }.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await NotificationQueues.DeclareGenericRequestQueuesAsync(channel);
        await using var context = TestDb.Create(nameof(SameMessageDeliveredTwice_IsAcknowledgedWithoutRepeatingDurableNotificationOrEmail));
        var user = new NotificationUser(Guid.NewGuid(), "test@example.com", null, "test");
        context.NotificationUsers.Add(user);
        await context.SaveChangesAsync();
        var template = NotificationTemplate.Create("test.redelivery", "Test");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        var harness = NotificationServiceHarness.Create(context, template);
        using var services = new ServiceCollection().AddSingleton<INotificationService>(harness.Service).BuildServiceProvider();
        var factory = new ExistingConnection(connection);
        using var worker = new GenericNotificationWorker(factory, services, NullLogger<GenericNotificationWorker>.Instance);
        var publisher = new RabbitMqMessagePublisher(factory, NullLogger<RabbitMqMessagePublisher>.Instance);
        await worker.StartAsync(default);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while ((await channel.QueueDeclarePassiveAsync(NotificationQueues.GenericRequest)).ConsumerCount == 0)
                await Task.Delay(50, timeout.Token);
            var request = new GenericNotificationRequest { TargetUserId = user.Id, TemplateCode = template.Code, Data = new() };
            var id = Guid.NewGuid().ToString("n");
            Assert.True(await publisher.PublishAsync(NotificationQueues.GenericRequest, id, request));
            // Wait for the first ACK before sending the duplicate; no DbContext use during dispatch.
            await WaitForAckAsync(channel, timeout.Token);
            Assert.True(await publisher.PublishAsync(NotificationQueues.GenericRequest, id, request));
            await WaitForAckAsync(channel, timeout.Token);
        }
        finally { await worker.StopAsync(default); }
        Assert.Equal(1, await context.Notifications.CountAsync());
        Assert.Equal(1, harness.Email.SendCount);
    }

    private static async Task WaitForAckAsync(IChannel channel, CancellationToken ct)
    {
        // Passive declarations expose ready messages only; basic.get is never used to consume test data.
        await Task.Delay(250, ct);
        while ((await channel.QueueDeclarePassiveAsync(NotificationQueues.GenericRequest)).MessageCount > 0)
            await Task.Delay(50, ct);
        await Task.Delay(250, ct);
    }

    private sealed class ExistingConnection(IConnection connection) : IRabbitMqConnectionFactory
    {
        public IConnection GetConnection() => connection;
    }
}
