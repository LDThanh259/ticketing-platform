using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment;
using Ticketing.Payment.Application;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OutboxLaneRoutingTests
{
    [Fact]
    public async Task PayPalWebhook_IsClaimedByRegisteredMoneyWorkerIndependentlyOfMedia()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddPaymentModule(configuration);
        services.AddSingleton(new OutboxConsumerRegistration("media.ready"));
        await using var provider = services.BuildServiceProvider();
        var repository = new InMemoryOutboxRepository();
        await repository.WriteAsync("media", "image", "media.ready", new { });
        await repository.WriteAsync("payment", "webhook", PayPalWebhookOutboxConsumer.EventTypeName, new { });

        var money = Assert.Single(await repository.ClaimPendingAsync(
            10, OutboxLane.Money, Program.GetOutboxEventTypes(provider, OutboxLane.Money)));
        Assert.Equal(PayPalWebhookOutboxConsumer.EventTypeName, money.EventType);
        var auxiliary = Assert.Single(await repository.ClaimPendingAsync(
            10, OutboxLane.Auxiliary, Program.GetOutboxEventTypes(provider, OutboxLane.Auxiliary)));
        Assert.Equal("media.ready", auxiliary.EventType);

        await repository.QuarantineAsync(money.Id, money.Attempts, "test");
        Assert.Equal(1, (await repository.GetQuarantinedCountsByGroupAsync())["money"]);
    }
}
