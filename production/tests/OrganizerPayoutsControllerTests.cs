using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Api.Controllers;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OrganizerPayoutsControllerTests
{
    [Fact]
    public async Task PayoutAdvancesInOrderAndShowsReceiptOnlyAfterConfirmation()
    {
        await using var db = CreateDb();
        var actorId = Guid.NewGuid();
        var audit = new InMemoryAuditLogService();
        var orderId = await SeedOrderAsync(db, PayoutStatus.Calculated, payableMinor: 900);
        var controller = CreateController(db, audit, actorId);

        Assert.IsType<ConflictObjectResult>(await controller.Schedule(orderId, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.Reconcile(orderId, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.Schedule(orderId, CancellationToken.None));

        var scheduled = Body(await controller.Get(orderId, CancellationToken.None));
        Assert.Equal("PayoutScheduled", scheduled.GetProperty("status").GetString());
        Assert.Null(scheduled.GetProperty("payoutReference").GetString());
        Assert.True(scheduled.GetProperty("confirmedBy").ValueKind == JsonValueKind.Null);

        Assert.IsType<BadRequestObjectResult>(await controller.Confirm(
            orderId, new ConfirmPayoutRequest(" "), CancellationToken.None));
        var confirmed = Assert.IsType<OkObjectResult>(await controller.Confirm(
            orderId, new ConfirmPayoutRequest("bank-ref-123"), CancellationToken.None));
        using var receipt = JsonDocument.Parse(JsonSerializer.Serialize(confirmed.Value));
        Assert.Equal("PayoutConfirmed", receipt.RootElement.GetProperty("status").GetString());
        Assert.Equal("bank-ref-123", receipt.RootElement.GetProperty("payoutReference").GetString());
        Assert.Equal(actorId, receipt.RootElement.GetProperty("confirmedBy").GetGuid());
        Assert.Contains(audit.Entries, entry => entry.Action == "payout.reconciled");
        Assert.Contains(audit.Entries, entry => entry.Action == "payout.scheduled");
        Assert.Contains(audit.Entries, entry => entry.Action == "payout.confirmed");
    }

    [Fact]
    public async Task UnknownHistoricalPayableCannotBeReconciledAsZero()
    {
        await using var db = CreateDb();
        var orderId = await SeedOrderAsync(db, payoutStatus: null, payableMinor: null);
        var controller = CreateController(db, new InMemoryAuditLogService(), Guid.NewGuid());

        var conflict = Assert.IsType<ConflictObjectResult>(
            await controller.Reconcile(orderId, CancellationToken.None));
        using var response = JsonDocument.Parse(JsonSerializer.Serialize(conflict.Value));
        Assert.Equal("payout_unknown", response.RootElement.GetProperty("error").GetString());
        Assert.Null((await db.Orders.SingleAsync(order => order.Id == orderId)).OrganizerPayableMinor);
    }

    [Fact]
    public async Task ConfirmRejectsOrderWhileRefundIsPending()
    {
        await using var db = CreateDb();
        var orderId = await SeedOrderAsync(db, PayoutStatus.PayoutScheduled, payableMinor: 900);
        var order = await db.Orders.SingleAsync(item => item.Id == orderId);
        order.Status = OrderStatus.RefundPending;
        await db.SaveChangesAsync();
        var controller = CreateController(db, new InMemoryAuditLogService(), Guid.NewGuid());

        var conflict = Assert.IsType<ConflictObjectResult>(await controller.Confirm(
            orderId, new ConfirmPayoutRequest("bank-ref-123"), CancellationToken.None));
        using var response = JsonDocument.Parse(JsonSerializer.Serialize(conflict.Value));
        Assert.Equal("order_not_settled", response.RootElement.GetProperty("error").GetString());
        Assert.Equal(PayoutStatus.PayoutScheduled,
            (await db.Orders.SingleAsync(item => item.Id == orderId)).PayoutStatus);
    }

    [Fact]
    public void ControllerRequiresTheDedicatedGlobalPayoutPermission()
    {
        var permission = Assert.Single(typeof(OrganizerPayoutsController)
            .GetCustomAttributes(typeof(RequirePermissionAttribute), inherit: true)
            .Cast<RequirePermissionAttribute>());
        Assert.Equal("financial.payouts.manage.global", permission.Permission);
    }

    [Theory]
    [InlineData(nameof(OrganizerPayoutsController.Reconcile))]
    [InlineData(nameof(OrganizerPayoutsController.Schedule))]
    [InlineData(nameof(OrganizerPayoutsController.Confirm))]
    public void PayoutMutationsUseTheGlobalPrivilegedMfaPolicy(string actionName)
    {
        var action = typeof(OrganizerPayoutsController).GetMethod(actionName)!;
        var policies = action.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Select(attribute => attribute.Policy);

        Assert.Contains("PrivilegedMfa", policies);
    }

    private static async Task<Guid> SeedOrderAsync(BookingDbContext db, PayoutStatus? payoutStatus, long? payableMinor)
    {
        var actorId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var policyId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        db.Holds.Add(new Hold
        {
            Id = holdId, ShowId = Guid.NewGuid(), ActorId = actorId, Status = HoldStatus.Active,
            ExpiresAt = now.AddMinutes(15), CreatedAt = now
        });
        db.FeePolicies.Add(new FeePolicy
        {
            Id = policyId, Version = 1, Status = FeePolicyStatus.Retired, EffectiveFrom = now.AddDays(-1),
            FeeType = PlatformFeeType.FixedPerOrder, FixedPerOrderMinor = 0,
            VatEnabled = false, RoundingMode = FeeRoundingMode.HalfUp,
            CurrencyCodesJson = "[]", FeeBearer = FeeBearer.Organizer, CreatedAt = now.AddDays(-1)
        });
        db.Orders.Add(new Order
        {
            Id = orderId, HoldId = holdId, ActorId = actorId, Status = OrderStatus.Paid,
            AmountMinor = 1_000, TicketSubtotalMinor = 1_000, PlatformFeeMinor = 100,
            VatOnFeeMinor = 0, BuyerTotalMinor = 1_000, FeeBearer = nameof(FeeBearer.Organizer),
            FeePolicyId = policyId, FeePolicyVersion = 1, Currency = "VND",
            OrganizerPayableMinor = payableMinor, PayoutStatus = payoutStatus,
            ExpiresAt = now, PaidAt = now, CreatedAt = now
        });
        await db.SaveChangesAsync();
        return orderId;
    }

    private static BookingDbContext CreateDb() => new(new DbContextOptionsBuilder<BookingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
        .Options);

    private static OrganizerPayoutsController CreateController(
        BookingDbContext db, InMemoryAuditLogService audit, Guid actorId) =>
        new(db, new TestCurrentUser(actorId), audit)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static JsonElement Body(IActionResult result) =>
        JsonDocument.Parse(JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value)).RootElement.Clone();

    private sealed class TestCurrentUser(Guid userId) : ICurrentUserContext
    {
        public Guid? UserId => userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => ["admin"];
        public bool HasRole(string role) => Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
    }
}
