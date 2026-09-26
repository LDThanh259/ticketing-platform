using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Application;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Provisioning GA phải idempotent NGAY TRONG transaction bao quanh của
/// EventPublishedConsumer. Trước đây đường GA insert bằng EF rồi bắt
/// DbUpdateException 23505: trong PostgreSQL, một unique violation abort cả
/// transaction nên lần provision lặp lại sẽ lỗi 25P02 thay vì trả về winner —
/// message bị giết thay vì replay an toàn.
/// </summary>
[Collection("InventoryDb")]
public sealed class GaProvisioningIdempotencyTests(InventoryTestFixture db) : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ProvisionGaBucket_TwiceInSameTransaction_ReusesWinnerAndKeepsTransactionUsable()
    {
        var showId = Guid.NewGuid();
        var ticketTypeId = Guid.NewGuid();
        await using var context = db.CreateDb();
        var service = new InventoryProvisioningService(context);
        await using var transaction = await context.Database.BeginTransactionAsync();

        var first = await service.ProvisionGaBucketAsync(showId, ticketTypeId, 50);
        // Lần hai giống hệt lúc replay message (unique index TicketTypeId).
        var second = await service.ProvisionGaBucketAsync(showId, ticketTypeId, 50);
        await transaction.CommitAsync();

        Assert.NotNull(first);
        Assert.Equal(first, second);
        // Transaction còn dùng được sau lần lặp = không bị abort ở giữa chừng.
        await using var verify = db.CreateDb();
        Assert.Equal(1, await verify.InventoryBuckets.CountAsync(b => b.TicketTypeId == ticketTypeId));
    }

    [Fact]
    public async Task ProvisionGaBucket_WinnerWithDifferentCapacity_FailsClosed()
    {
        var ticketTypeId = Guid.NewGuid();
        await using var context = db.CreateDb();
        var service = new InventoryProvisioningService(context);
        await service.ProvisionGaBucketAsync(Guid.NewGuid(), ticketTypeId, 50);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ProvisionGaBucketAsync(Guid.NewGuid(), ticketTypeId, 80));
    }
}
