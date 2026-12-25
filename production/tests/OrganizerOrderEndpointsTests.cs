using Ticketing.Core.Contracts.EventAccess;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Api.Controllers;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Models.Responses;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// <c>/api/catalog/events/mine/orders</c>: bộ lọc sự kiện/suất/ngày, chi tiết đơn và CSV.
/// Bảo vệ hai điều: bộ lọc không mở rộng phạm vi ra ngoài tổ chức của mình, và dữ liệu
/// người mua chỉ lộ khi có quyền.
/// </summary>
public sealed class OrganizerOrderEndpointsTests
{
    private static readonly Guid Organizer = Guid.NewGuid();
    private static readonly Guid Organization = Guid.NewGuid();
    private static readonly DateTime Base = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Vai trò "organizer" (có quyền tổ chức xem đơn) được giao làm quản lý trên sự kiện của người
    /// khác: qua được kiểm quyền tổ chức, nhưng quản lý sự kiện Đợt 1 không có quyền xem đơn, nên
    /// danh sách đơn của sự kiện đó phải rỗng; sự kiện mình tạo vẫn xem được.
    /// </summary>
    [Fact]
    public async Task EventRoute_RequiresEventPermission_NotJustOrganizationPermission()
    {
        await using var h = await Harness.CreateAsync();
        var (assigned, assignedShow, _) = h.AddEvent("Được giao", Guid.NewGuid(), Organization);
        var (own, ownShow, _) = h.AddEvent("Của mình", Organizer, Organization);
        await h.Catalog.SaveChangesAsync();
        h.AddOrder(assignedShow, Base.AddDays(1));
        h.AddOrder(ownShow, Base.AddDays(1));
        await h.Booking.SaveChangesAsync();
        var evaluator = new GrantedEvents(new()
        {
            [assigned] = [.. EventPermissionMatrix.RolePermissions[EventRoleCodes.Manager]],
            [own] = [EventPermissions.Read, EventPermissions.OrdersRead]
        });

        var controller = h.Controller(eventScope: new global::Ticketing.Catalog.Application.EventScope(null!, evaluator, new FlagOn()));

        Assert.Equal(0, Json(await controller.List(assigned, null, null)).GetProperty("total").GetInt64());
        Assert.Equal(1, Json(await controller.List(own, null, null)).GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task List_FiltersByEventShowAndCreatedWindow_WithinOwnScopeOnly()
    {
        await using var h = await Harness.CreateAsync();
        var (eventA, showA1, showA2) = h.AddEvent("A", Organizer, Organization, shows: 2);
        var (eventB, showB, _) = h.AddEvent("B", Organizer, Organization);
        var (_, foreignShow, _) = h.AddEvent("Foreign", Guid.NewGuid(), Guid.NewGuid());
        await h.Catalog.SaveChangesAsync();
        h.AddOrder(showA1, Base.AddDays(1));
        h.AddOrder(showA2, Base.AddDays(2));
        h.AddOrder(showB, Base.AddDays(3));
        h.AddOrder(foreignShow, Base.AddDays(1));
        await h.Booking.SaveChangesAsync();

        var controller = h.Controller();

        Assert.Equal(3, Total(await controller.ListOrganizerOrders(null, null)));
        Assert.Equal(2, Total(await controller.ListOrganizerOrders(null, null, eventId: eventA)));
        Assert.Equal(1, Total(await controller.ListOrganizerOrders(null, null, eventId: eventA, showId: showA2)));
        Assert.Equal(0, Total(await controller.ListOrganizerOrders(null, null, eventId: eventB, showId: showA1)));
        Assert.Equal(0, Total(await controller.ListOrganizerOrders(null, null, showId: foreignShow)));
        Assert.Equal(1, Total(await controller.ListOrganizerOrders(null, null, from: Base.AddDays(2), to: Base.AddDays(3))));
        Assert.IsType<BadRequestResult>(await controller.ListOrganizerOrders(null, null, from: Base.AddDays(3), to: Base.AddDays(2)));
    }

    [Fact]
    public async Task List_FiltersByLatestPaymentMethod_IncludingOrdersWithoutAttempt()
    {
        await using var h = await Harness.CreateAsync();
        var (_, show, _) = h.AddEvent("A", Organizer, Organization);
        await h.Catalog.SaveChangesAsync();
        var paypal = h.AddOrder(show, Base.AddDays(1));
        var switched = h.AddOrder(show, Base.AddDays(1));
        h.AddOrder(show, Base.AddDays(1)); // chưa có lần thanh toán
        await h.Booking.SaveChangesAsync();
        var cash = Attempt(switched, PaymentStatus.Paid, 100);
        cash.Provider = "Cash";
        cash.CreatedAt = Base.AddDays(1).AddHours(2);
        h.Payment.PaymentAttempts.AddRange(Attempt(paypal, PaymentStatus.Paid, 100), Attempt(switched, PaymentStatus.Expired, 100), cash);
        await h.Payment.SaveChangesAsync();

        var controller = h.Controller();

        Assert.Equal(1, Total(await controller.ListOrganizerOrders(null, null, paymentMethod: "paypal")));
        Assert.Equal(1, Total(await controller.ListOrganizerOrders(null, null, paymentMethod: "Cash")));
        Assert.Equal(1, Total(await controller.ListOrganizerOrders(null, null, paymentMethod: "none")));
        Assert.Equal(0, Total(await controller.ListOrganizerOrders(null, null, paymentMethod: "BankTransfer")));
        Assert.IsType<BadRequestResult>(await controller.ListOrganizerOrders(null, null, paymentMethod: "Bitcoin"));
    }

    [Fact]
    public async Task Detail_MasksEmailWithoutPermission_AndHidesForeignOrders()
    {
        await using var h = await Harness.CreateAsync();
        var (_, show, _) = h.AddEvent("A", Organizer, Organization);
        var (_, foreignShow, _) = h.AddEvent("Foreign", Guid.NewGuid(), Guid.NewGuid());
        await h.Catalog.SaveChangesAsync();
        var mine = h.AddOrder(show, Base.AddDays(1), OrderStatus.Paid, email: "buyer@example.com");
        var foreign = h.AddOrder(foreignShow, Base.AddDays(1));
        await h.Booking.SaveChangesAsync();
        h.Payment.PaymentAttempts.Add(new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = mine, ActorId = Guid.NewGuid(), IdempotencyKey = "k", Provider = "PayPal",
            ProviderReference = "PP-1", AmountMinor = 1000, Currency = "USD", Status = PaymentStatus.Paid,
            ExpiresAt = Base.AddDays(2), CreatedAt = Base.AddDays(1).AddMinutes(1), PaidAt = Base.AddDays(1).AddMinutes(2)
        });
        await h.Payment.SaveChangesAsync();

        var masked = Json(await h.Controller().GetOrganizerOrder(mine));
        Assert.Equal("b***@example.com", masked.GetProperty("buyer").GetProperty("email").GetString());
        Assert.True(masked.GetProperty("buyer").GetProperty("emailMasked").GetBoolean());
        Assert.Equal(new string?[] { "created", "paymentStarted", "paid" },
            masked.GetProperty("timeline").EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToArray());

        var full = Json(await h.Controller(allowEmail: true).GetOrganizerOrder(mine));
        Assert.Equal("buyer@example.com", full.GetProperty("buyer").GetProperty("email").GetString());

        Assert.IsType<NotFoundResult>(await h.Controller(allowEmail: true).GetOrganizerOrder(foreign));
    }

    [Fact]
    public async Task Export_WritesCsvWithoutBuyerPii_NeutralizesFormulas_AndAudits()
    {
        await using var h = await Harness.CreateAsync();
        var (_, show, _) = h.AddEvent("=HYPERLINK(\"x\")", Organizer, Organization);
        await h.Catalog.SaveChangesAsync();
        h.AddOrder(show, Base.AddDays(1), OrderStatus.Paid, email: "buyer@example.com", eventName: "=HYPERLINK(\"x\")");
        await h.Booking.SaveChangesAsync();

        var file = Assert.IsType<FileContentResult>(await h.Controller().ExportOrganizerOrders(null, null));
        var text = Encoding.UTF8.GetString(file.FileContents).TrimStart('\uFEFF');
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.StartsWith("order_id,created_at_utc", lines[0]);
        // Không có LF lẻ: test này từng chỉ qua trên Windows vì tiêu đề dùng xuống dòng của hệ điều hành.
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", lines[1]);
        Assert.DoesNotContain("buyer@example.com", text);
        Assert.Single(h.Audit.Entries, e => e.Action == "order.export");
    }

    [Fact]
    public async Task CancelPreview_CountsWhatCancellationWouldRefund_WithinOwnScope()
    {
        await using var h = await Harness.CreateAsync();
        var (eventId, show, _) = h.AddEvent("A", Organizer, Organization);
        var (foreignEvent, _, _) = h.AddEvent("Foreign", Guid.NewGuid(), Guid.NewGuid());
        await h.Catalog.SaveChangesAsync();
        var paid = h.AddOrder(show, Base.AddDays(1), OrderStatus.Paid);
        var refunded = h.AddOrder(show, Base.AddDays(1), OrderStatus.Refunded);
        h.AddOrder(show, DateTime.UtcNow, OrderStatus.PendingPayment); // còn hạn 15 phút
        await h.Booking.SaveChangesAsync();
        h.Payment.PaymentAttempts.AddRange(
            Attempt(paid, PaymentStatus.Paid, 1200),
            Attempt(paid, PaymentStatus.Expired, 999),
            Attempt(refunded, PaymentStatus.Refunded, 500));
        await h.Payment.SaveChangesAsync();

        var controller = new OrganizerEventCancellationController(h.Catalog, h.Booking, h.Payment, h.Ticketing,
            new BookingPaymentState(h.Booking, null!), new User(Organizer))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers["X-Organization-Id"] = Organization.ToString("D");

        var result = await controller.GetCancelPreview(eventId, CancellationToken.None);
        var preview = Assert.IsType<OkObjectResult>(result.Result).Value as ApiResponse<OrganizerCancelPreviewDto>;
        var data = preview!.Data!;
        Assert.True(data.CanCancel);
        Assert.Equal(1, data.PaidOrders);
        Assert.Equal(1, data.PendingPaymentOrders);
        Assert.Equal(1200, data.RefundTotalMinor);
        Assert.Equal(1, data.RefundablePayments);
        Assert.Equal("USD", data.Currency);

        Assert.IsType<NotFoundResult>((await controller.GetCancelPreview(foreignEvent, CancellationToken.None)).Result);
    }

    private static PaymentAttempt Attempt(Guid orderId, PaymentStatus status, long amount) => new()
    {
        Id = Guid.NewGuid(), OrderId = orderId, ActorId = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid().ToString("N"),
        Provider = "PayPal", ProviderReference = Guid.NewGuid().ToString("N"), AmountMinor = amount, Currency = "USD",
        Status = status, ExpiresAt = Base.AddDays(2), CreatedAt = Base.AddDays(1)
    };

    private static long Total(IActionResult result) => Json(result).GetProperty("total").GetInt64();

    private static JsonElement Json(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private sealed class Harness : IAsyncDisposable
    {
        public required CatalogDbContext Catalog { get; init; }
        public required BookingDbContext Booking { get; init; }
        public required PaymentDbContext Payment { get; init; }
        public required TicketingDbContext Ticketing { get; init; }
        public RecordingAuditLogWriter Audit { get; } = new();

        public static Task<Harness> CreateAsync()
        {
            var name = Guid.NewGuid().ToString("N");
            return Task.FromResult(new Harness
            {
                Catalog = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseInMemoryDatabase(name + "c").Options),
                Booking = new BookingDbContext(new DbContextOptionsBuilder<BookingDbContext>().UseInMemoryDatabase(name + "b").Options),
                Payment = new PaymentDbContext(new DbContextOptionsBuilder<PaymentDbContext>().UseInMemoryDatabase(name + "p").Options),
                Ticketing = new TicketingDbContext(new DbContextOptionsBuilder<TicketingDbContext>().UseInMemoryDatabase(name + "t").Options),
            });
        }

        public (Guid EventId, Guid FirstShow, Guid SecondShow) AddEvent(string title, Guid organizer, Guid organization, int shows = 1)
        {
            var start = Base.AddDays(30);
            var ev = Event.Create(title, null, null, EventMode.Online, null, null, null, null, null, null, null, null,
                null, null, null, null, null, null, null, organizer, start, start.AddDays(2),
                now: Base, organizationId: organization);
            var first = ev.AddShow(start, start.AddHours(2), Base);
            var second = shows > 1 ? ev.AddShow(start.AddDays(1), start.AddDays(1).AddHours(2), Base) : first;
            Catalog.Events.Add(ev);
            return (ev.Id, first.Id, second.Id);
        }

        public Guid AddOrder(Guid showId, DateTime createdAt, OrderStatus status = OrderStatus.Paid, string? email = null, string? eventName = null)
        {
            var hold = new Hold
            {
                Id = Guid.NewGuid(), ShowId = showId, ActorId = Guid.NewGuid(), Status = HoldStatus.Converted,
                ExpiresAt = createdAt.AddMinutes(15), CreatedAt = createdAt
            };
            var order = LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = Guid.NewGuid(), HoldId = hold.Id, ActorId = hold.ActorId, Status = status, AmountMinor = 1000,
                Currency = "USD", ExpiresAt = createdAt.AddMinutes(15), CreatedAt = createdAt,
                PaidAt = status == OrderStatus.Paid ? createdAt.AddMinutes(2) : null,
                TicketSubtotalMinor = 1000, PlatformFeeMinor = 0, PlatformFeeRefundedMinor = 0, VatOnFeeMinor = 0,
                BuyerTotalMinor = 1000, FeeBearer = "Organizer",
                FeePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20"), FeePolicyVersion = 0,
                ShowId = showId, EventName = eventName, BuyerEmail = email, BuyerFullName = "Khách", Hold = hold
            });
            Booking.Holds.Add(hold);
            Booking.Orders.Add(order);
            return order.Id;
        }

        public OrderOperationsController Controller(bool allowEmail = false, global::Ticketing.Catalog.Application.EventScope? eventScope = null)
        {
            var controller = new OrderOperationsController(Booking, Payment, Ticketing, Catalog,
                new User(Organizer), new Decisions(allowEmail), scopeFactory: null!, Audit, eventScope)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            controller.Request.Headers["X-Organization-Id"] = Organization.ToString("D");
            return controller;
        }

        public async ValueTask DisposeAsync()
        {
            await Catalog.DisposeAsync();
            await Booking.DisposeAsync();
            await Payment.DisposeAsync();
            await Ticketing.DisposeAsync();
        }
    }

    private sealed class FlagOn : IFeatureFlags
    {
        public bool IsEnabled(string feature) => true;
    }

    private sealed class GrantedEvents(Dictionary<Guid, string[]> grants) : IEventAccessEvaluator
    {
        public Task<bool> CanAsync(Guid userId, Guid eventId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult(grants.TryGetValue(eventId, out var granted) && granted.Contains(eventPermission));

        public Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult<EventAccessDto?>(null);

        public Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
            Guid userId, Guid? organizationId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<Guid>>(grants.Where(g => g.Value.Contains(eventPermission)).Select(g => g.Key).ToArray());
    }

    private sealed class User(Guid id) : ICurrentUserContext
    {
        public Guid? UserId => id;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];
        public bool HasRole(string role) => false;
    }

    private sealed class Decisions(bool allowEmail) : IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult(orgId == Organization
                && (permissionKey == "catalog.events.reports.read" || (allowEmail && permissionKey == "catalog.events.attendees.email.read")));

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
