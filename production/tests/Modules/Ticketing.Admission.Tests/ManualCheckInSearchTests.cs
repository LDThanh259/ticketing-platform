using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Booking.Application.Queries;
using Ticketing.Ticketing.Application;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Tìm vé cho màn check-in thủ công trên PostgreSQL thật: Booking tìm người mua, Ticketing tìm vé,
/// Admission trả trạng thái đã vào cổng — đúng ba truy vấn mà controller ghép lại.
/// </summary>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class ManualCheckInSearchTests(AdmissionPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [AdmissionPostgresFact]
    public async Task FindsTicketsByBuyerNameEmailPhoneAndOrderCode()
    {
        var showId = Guid.NewGuid();
        var lan = await SeedOrderAsync(showId, "Nguyễn Thị Lan", "Lan.Nguyen@Example.com", "0901 234 567", ["A-1", "A-2"]);
        var minh = await SeedOrderAsync(showId, "Trần Minh", "minh@example.com", "+84 912 000 111", ["B-5"]);
        await SeedOrderAsync(Guid.NewGuid(), "Nguyễn Thị Lan", "lan.nguyen@example.com", "0901234567", ["A-1"]);

        Assert.Equal(lan.Tickets.Order(), await SearchAsync(showId, "thị lan"));
        Assert.Equal(lan.Tickets.Order(), await SearchAsync(showId, "lan.nguyen@example.com"));
        Assert.Equal(lan.Tickets.Order(), await SearchAsync(showId, "901234567"));
        Assert.Equal(minh.Tickets.Order(), await SearchAsync(showId, "0912000111"));
        Assert.Equal(minh.Tickets.Order(), await SearchAsync(showId, "#" + minh.OrderId.ToString("N")[..8].ToUpperInvariant()));
    }

    [AdmissionPostgresFact]
    public async Task EmailMustMatchExactly_SoAddressesCannotBeEnumerated()
    {
        var showId = Guid.NewGuid();
        await SeedOrderAsync(showId, "Lan", "lan.nguyen@example.com", "0901234567", ["A-1"]);

        Assert.Empty(await SearchAsync(showId, "@example.com"));
    }

    [AdmissionPostgresFact]
    public async Task FindsTicketsByTicketCodeAndSeat_AndReportsCheckInMethod()
    {
        var showId = Guid.NewGuid();
        var order = await SeedOrderAsync(showId, "Lan", "lan@example.com", "0901234567", ["VIP-07", "VIP-08"]);
        var first = order.Tickets[0];

        var byCode = await SearchAsync(showId, first.ToString("N")[..8].ToUpperInvariant());
        Assert.Contains(first, byCode);
        Assert.Equal(order.Tickets.Order(), await SearchAsync(showId, "vip-0"));

        await using (var db = fixture.CreateAdmissionDb())
        {
            db.CheckIns.Add(new CheckIn
            {
                Id = Guid.NewGuid(), TicketId = first, ShowId = showId, Method = CheckInMethod.Manual,
                StaffUserId = Guid.NewGuid(), CheckedInAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using var admission = fixture.CreateAdmissionDb();
        var checkIns = await new OrganizerCheckInQueries(admission).GetTicketCheckInsAsync(order.Tickets);
        Assert.Equal(CheckInMethod.Manual, checkIns[first].Method);
        Assert.Null(checkIns[first].GateId);
        Assert.False(checkIns.ContainsKey(order.Tickets[1]));
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIns_AreNotCountedAgainstAnyGate()
    {
        var showId = Guid.NewGuid();
        var order = await SeedOrderAsync(showId, "Lan", "lan@example.com", "0901234567", ["A-1"]);
        await using (var db = fixture.CreateAdmissionDb())
        {
            db.CheckIns.Add(new CheckIn
            {
                Id = Guid.NewGuid(), TicketId = order.Tickets[0], ShowId = showId, Method = CheckInMethod.Manual,
                StaffUserId = Guid.NewGuid(), CheckedInAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using var admission = fixture.CreateAdmissionDb();
        var queries = new OrganizerCheckInQueries(admission);
        var summary = await queries.GetOperationsSummaryAsync([showId], DateTime.UtcNow.AddMinutes(1));
        var totals = await queries.GetTotalsAsync([showId]);

        Assert.Empty(summary.ByGate);
        Assert.Equal(1, totals.CheckedInCount);
    }

    private async Task<List<Guid>> SearchAsync(Guid showId, string q)
    {
        await using var booking = fixture.CreateBookingDb();
        await using var ticketing = fixture.CreateTicketingDb();
        var items = await new OrganizerOrderQueries(booking).FindOrderItemIdsForCheckInAsync(showId, q, 500);
        var rows = await new OrganizerTicketQueries(ticketing).SearchShowTicketsAsync(showId, q, items, 50);
        return [.. rows.Select(r => r.TicketId).Order()];
    }

    private sealed record SeededOrder(Guid OrderId, List<Guid> Tickets);

    private async Task<SeededOrder> SeedOrderAsync(
        Guid showId, string name, string email, string phone, string[] seats)
    {
        var actorId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var tickets = seats.Select(_ => Guid.NewGuid()).ToList();

        await using (var booking = fixture.CreateBookingDb())
        {
            booking.Holds.Add(new global::Ticketing.Booking.Domain.Hold
            {
                Id = holdId, ShowId = showId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.HoldStatus.Active,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
            });
            var order = LegacyZeroOrderSnapshot.Apply(new global::Ticketing.Booking.Domain.Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.OrderStatus.Paid,
                AmountMinor = 12500, Currency = "VND",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                PaidAt = DateTime.UtcNow.AddMinutes(-1)
            });
            order.BuyerFullName = name;
            order.BuyerEmail = email;
            order.BuyerPhone = phone;
            order.TermsAccepted = true;
            order.TermsVersion = "test";
            order.TermsAcceptedAt = DateTime.UtcNow;
            booking.Orders.Add(order);
            booking.OrderItems.Add(new global::Ticketing.Booking.Domain.OrderItem
            {
                Id = itemId, OrderId = orderId, TicketTypeId = Guid.NewGuid(), TicketTypeName = "Thường",
                UnitPriceMinor = 12500, Quantity = seats.Length
            });
            await booking.SaveChangesAsync();
        }

        await using (var ticketing = fixture.CreateTicketingDb())
        {
            for (var i = 0; i < seats.Length; i++)
            {
                ticketing.Tickets.Add(new global::Ticketing.Ticketing.Domain.Ticket
                {
                    Id = tickets[i], OrderItemId = itemId, Ordinal = i + 1, ShowId = showId,
                    ActorId = actorId, Status = global::Ticketing.Ticketing.Domain.TicketStatus.Issued,
                    TokenVersion = 1, SeatLabel = seats[i], CreatedAt = DateTime.UtcNow
                });
            }
            await ticketing.SaveChangesAsync();
        }

        return new SeededOrder(orderId, tickets);
    }
}
