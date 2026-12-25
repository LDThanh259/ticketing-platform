using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Xunit;

public sealed class OrderTransferInstructionsQueryTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly Guid EventId = Guid.NewGuid();

    private static BookingDbContext NewDb() => new(new DbContextOptionsBuilder<BookingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class Payees(CatalogEventPayeeDto? payee) : ICatalogEventPayeeReader
    {
        public List<Guid> Calls { get; } = [];
        public Task<CatalogEventPayeeDto?> GetPayeeAsync(Guid eventId, CancellationToken cancellationToken = default)
        {
            Calls.Add(eventId);
            return Task.FromResult(eventId == EventId ? payee : null);
        }
    }

    private static readonly CatalogEventPayeeDto Payee = new("Vietcombank", "CN Hà Nội", "0011004267890", "CONG TY TNHH SU KIEN");

    private static async Task<Order> Seed(BookingDbContext db, OrderStatus status = OrderStatus.PendingPayment,
        DateTime? expiresAt = null, Guid? actor = null, Guid? eventId = null)
    {
        var hold = new Hold { Id = Guid.NewGuid(), ActorId = actor ?? Actor, ShowId = Guid.NewGuid() };
        var order = new Order
        {
            Id = Guid.Parse("5ca3f59e-5b38-4224-b85c-7ef45a90c0b8"), ActorId = actor ?? Actor, Hold = hold, HoldId = hold.Id,
            Status = status, ExpiresAt = expiresAt ?? DateTime.UtcNow.AddMinutes(10), FeeBearer = "Buyer",
            Currency = "USD", AmountMinor = 18, BuyerTotalMinor = 20, EventId = eventId ?? EventId,
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task PendingOrder_ReturnsPayeeBuyerTotalAndShortReference()
    {
        await using var db = NewDb();
        var order = await Seed(db);
        var result = await new OrderTransferInstructionsQuery(db, new Payees(Payee)).GetAsync(order.Id, Actor, default);

        Assert.Equal(OrderTransferInstructionsOutcome.Found, result.Outcome);
        var view = result.View!;
        Assert.True(view.Available);
        Assert.Equal("5CA3F59E", view.Reference);
        Assert.Equal(20, view.AmountMinor);
        Assert.Equal("USD", view.Currency);
        Assert.Equal("0011004267890", view.AccountNumber);
        Assert.Equal("CONG TY TNHH SU KIEN", view.AccountHolder);
        Assert.Equal("Vietcombank", view.BankName);
        Assert.Equal("CN Hà Nội", view.BankBranch);
    }

    [Fact]
    public async Task OtherActorsOrder_IsNotFoundAndNeverReadsThePayee()
    {
        await using var db = NewDb();
        var order = await Seed(db);
        var payees = new Payees(Payee);
        var result = await new OrderTransferInstructionsQuery(db, payees).GetAsync(order.Id, Guid.NewGuid(), default);

        Assert.Equal(OrderTransferInstructionsOutcome.NotFound, result.Outcome);
        Assert.Null(result.View);
        Assert.Empty(payees.Calls);
    }

    [Theory]
    [InlineData(OrderStatus.Paid, 10)]
    [InlineData(OrderStatus.Expired, 10)]
    [InlineData(OrderStatus.PendingPayment, -1)]
    public async Task FinishedOrExpiredOrder_IsNotPayableAndHidesThePayee(OrderStatus status, int minutesLeft)
    {
        await using var db = NewDb();
        var order = await Seed(db, status, DateTime.UtcNow.AddMinutes(minutesLeft));
        var payees = new Payees(Payee);
        var result = await new OrderTransferInstructionsQuery(db, payees).GetAsync(order.Id, Actor, default);

        Assert.Equal(OrderTransferInstructionsOutcome.NotPayable, result.Outcome);
        Assert.Null(result.View);
        Assert.Empty(payees.Calls);
    }

    [Fact]
    public async Task EventWithoutAccount_IsUnavailableButKeepsAmountAndReference()
    {
        await using var db = NewDb();
        var order = await Seed(db);
        var result = await new OrderTransferInstructionsQuery(db, new Payees(null)).GetAsync(order.Id, Actor, default);

        var view = Assert.IsType<OrderTransferInstructionsView>(result.View);
        Assert.False(view.Available);
        Assert.Null(view.AccountNumber);
        Assert.Equal("5CA3F59E", view.Reference);
        Assert.Equal(20, view.AmountMinor);
    }
}
