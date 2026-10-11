using Ticketing.Booking.Api;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

[Collection("BookingPublicApi")]
public sealed class BookingRateLimitPostgresTests(BookingPublicApiFixture fixture) : IAsyncLifetime
{
    public async Task InitializeAsync() => await fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SeparateStoreInstancesShareActorAndIpBudgetsAtomically()
    {
        var tag = Guid.NewGuid().ToString("N");
        var first = new PostgresBookingRateLimitStore(fixture.ConnectionString);
        var second = new PostgresBookingRateLimitStore(fixture.ConnectionString);
        var window = TimeSpan.FromMinutes(1);

        var actorFirst = await first.ConsumeAsync(
            "test-actor-" + tag, "actor-a", "ip-a", 1, 10, window, CancellationToken.None);
        var actorSecond = await second.ConsumeAsync(
            "test-actor-" + tag, "actor-a", "ip-b", 1, 10, window, CancellationToken.None);
        var actorThird = await first.ConsumeAsync(
            "test-actor-" + tag, "actor-b", "ip-b", 1, 10, window, CancellationToken.None);

        Assert.True(actorFirst.Allowed);
        Assert.False(actorSecond.Allowed);
        Assert.True(actorThird.Allowed);

        var ipFirst = await first.ConsumeAsync(
            "test-ip-" + tag, "actor-b", "shared-ip", 1, 1, window, CancellationToken.None);
        var ipSecond = await second.ConsumeAsync(
            "test-ip-" + tag, "actor-c", "shared-ip", 1, 1, window, CancellationToken.None);
        var ipThird = await first.ConsumeAsync(
            "test-ip-" + tag, "actor-c", "other-ip", 1, 1, window, CancellationToken.None);

        Assert.True(ipFirst.Allowed);
        Assert.False(ipSecond.Allowed);
        Assert.True(ipThird.Allowed);
    }
}
