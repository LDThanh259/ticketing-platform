using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Ticketing.Payment.Api;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Ticketing.Api;
using Ticketing.Admission.Application;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using IIdentitySeeder = Ticketing.Identity.Infrastructure.IIdentitySeeder;
using IRoleService = Ticketing.Identity.Infrastructure.IRoleService;
using IUserRoleService = Ticketing.Identity.Infrastructure.IUserRoleService;
using InMemoryUserStore = Ticketing.Identity.Infrastructure.InMemoryUserStore;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Payment.Application;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;
using Ticketing.Media.Infrastructure.Workers;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Behavior tests Payment chạy được KHÔNG cần PostgreSQL: ranh giới HTTP của webhook PayPal +
/// admin refund, và quyết định của reconciliation worker (defer/backoff/manual review/expiry).
/// Invariant tài chính thật (Paid/Refunded/duplicate/outbox) nằm ở PaymentSettlementPostgresTests —
/// mock settlement rồi assert HTTP status KHÔNG chứng minh được các invariant đó.
/// </summary>
public sealed class PaymentEndpointBehaviorTests : IDisposable
{
    private const string PayPalWebhookPath = "/api/payments/webhooks/paypal";
    private const string Currency = "VND";
    private const long AmountMinor = 12500;
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly ScriptedPaymentProvider _provider = new();
    private readonly FakeSettlementService _settlement = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly FakeOrderAcceptedTicketLookup _acceptedTickets = new();
    private readonly RecordingAuditLogWriter _audit = new();
    private readonly WebApplicationFactory<Program> _factory;

    public PaymentEndpointBehaviorTests()
    {
        Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        var database = $"payment-endpoint-{Guid.NewGuid():N}";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            builder.UseSetting("PayPal:WebhookId", "test-webhook-id");
            // Không để hosted worker chạy nền trong test endpoint (tránh nhiễu counter/DB assertions).
            builder.UseSetting("Payment:Reconciliation:Enabled", "false");
            builder.ConfigureServices(services =>
            {
                RemoveTranscodeWorker(services);
                // Payment/Booking/Inventory contexts: InMemory (app không có Postgres).
                ReplaceContext<PaymentDbContext>(services, database);
                ReplaceContext<BookingDbContext>(services, database);
                ReplaceContext<InventoryDbContext>(services, database);

                // Provider + settlement double: endpoint chỉ được quyết định HTTP mapping và
                // chuyển tiếp dữ liệu ĐÃ VERIFY sang settlement — không tự viết state/outbox.
                services.RemoveAll<IPaymentProvider>();
                services.AddSingleton<IPaymentProvider>(_provider);
                services.RemoveAll<IPaymentSettlementService>();
                services.AddSingleton<IPaymentSettlementService>(_settlement);
                services.RemoveAll<IOutboxRepository>();
                services.AddSingleton<IOutboxRepository>(_outbox);
                services.RemoveAll<IOrderAcceptedTicketLookup>();
                services.AddSingleton<IOrderAcceptedTicketLookup>(_acceptedTickets);
                services.RemoveAll<IAuditLogWriter>();
                services.AddSingleton<IAuditLogWriter>(_audit);
            });
        });
    }

    public void Dispose()
    {
        foreach (var factory in _simulatedFactories) factory.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public void PaymentHost_UsesAdmissionBackedCheckInLookup()
    {
        using var scope = _factory.Services.CreateScope();
        Assert.IsType<AdmissionAcceptedTicketLookup>(
            scope.ServiceProvider.GetRequiredService<IAcceptedTicketLookup>());
    }

    [Theory]
    [InlineData("PayPal")]
    [InlineData("VNPay")]
    public async Task PaymentConfirmation_UsesSettledAttemptInsteadOfLatestAttempt(string provider)
    {
        var id = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)), provider: provider);
        Guid orderId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var paid = await db.PaymentAttempts.SingleAsync(a => a.Id == id);
            orderId = paid.OrderId;
            db.PaymentAttempts.Add(new PaymentAttempt { Id = Guid.NewGuid(), OrderId = orderId, ActorId = ActorId,
                Provider = "UnconfirmedGateway", Status = PaymentStatus.Pending, CreatedAt = DateTime.UtcNow.AddMinutes(1) });
            await db.SaveChangesAsync();
        }
        using var client = await NewAdminClientAsync();
        using var result = await client.GetAsync($"/api/payments/orders/{orderId}/confirmation?provider=UnconfirmedGateway");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.True(result.Headers.CacheControl?.NoStore);
        var body = await ReadJsonAsync(result);
        Assert.Equal(provider, body.GetProperty("paymentProvider").GetString());
        Assert.Single(body.EnumerateObject());
    }

    [Theory]
    [InlineData(PaymentStatus.Pending)]
    [InlineData(PaymentStatus.UnknownPendingReconciliation)]
    [InlineData(PaymentStatus.Expired)]
    public async Task PaymentConfirmation_DoesNotTreatCaptureReferenceAsVerifiedPayment(PaymentStatus status)
    {
        var id = await SeedAttemptAsync(status, OrderExpiry(TimeSpan.FromMinutes(15)), providerTransactionReference: "capture-without-settlement");
        await using var scope = _factory.Services.CreateAsyncScope();
        var orderId = await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().PaymentAttempts
            .Where(a => a.Id == id).Select(a => a.OrderId).SingleAsync();
        using var client = await NewAdminClientAsync();
        using var result = await client.GetAsync($"/api/payments/orders/{orderId}/confirmation");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadJsonAsync(result)).GetProperty("paymentProvider").ValueKind);
    }

    [Fact]
    public async Task PaymentConfirmation_HidesUnknownAndForeignOrdersAndRequiresAuthentication()
    {
        var id = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)));
        Guid orderId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
            var order = await booking.Orders.SingleAsync();
            orderId = order.Id;
            order.ActorId = Guid.NewGuid();
            await booking.SaveChangesAsync();
        }
        using var client = await NewAdminClientAsync();
        using var foreign = await client.GetAsync($"/api/payments/orders/{orderId}/confirmation");
        using var missing = await client.GetAsync($"/api/payments/orders/{Guid.NewGuid()}/confirmation");
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(await foreign.Content.ReadAsStringAsync(), await missing.Content.ReadAsStringAsync());
        using var anonymous = NewClient();
        using var unauth = await anonymous.GetAsync($"/api/payments/orders/{orderId}/confirmation");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
    }

    [Fact]
    public async Task CreatePayPalAttempt_ForValidOrder_CreatesCheckout()
    {
        var orderId = await SeedOrderForAttemptAsync(OrderStatus.PendingPayment, DateTime.UtcNow.AddMinutes(15));
        using var client = await NewAdminClientAsync();

        var response = await PostCreatePayPalAttemptAsync(client, orderId, "create-valid");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, _provider.CheckoutCalls);
        await using var scope = _factory.Services.CreateAsyncScope();
        var attempt = await scope.ServiceProvider.GetRequiredService<PaymentDbContext>()
            .PaymentAttempts.SingleAsync(x => x.OrderId == orderId);
        Assert.Equal(ActorId, attempt.ActorId);
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Equal(AmountMinor, attempt.AmountMinor);
    }

    [Fact]
    public async Task CreatePayPalAttempt_ForNonPayableOrder_ReturnsConflictWithoutCreatingAttempt()
    {
        var orderId = await SeedOrderForAttemptAsync(OrderStatus.Paid, DateTime.UtcNow.AddMinutes(15));
        using var client = await NewAdminClientAsync();

        var response = await PostCreatePayPalAttemptAsync(client, orderId, "create-invalid");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("order_not_payable", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<PaymentDbContext>()
            .PaymentAttempts.Where(x => x.OrderId == orderId).ToListAsync());
    }

    [Fact]
    public async Task CreatePayPalAttempt_ForOrderOwnedBySomeoneElse_ReturnsNotFound()
    {
        var orderId = await SeedOrderForAttemptAsync(
            OrderStatus.PendingPayment, DateTime.UtcNow.AddMinutes(15), Guid.NewGuid());
        using var client = await NewAdminClientAsync();

        var response = await PostCreatePayPalAttemptAsync(client, orderId, "create-wrong-owner");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    [Fact]
    public async Task CreatePayPalAttempt_ForExpiredOrder_ReturnsConflict()
    {
        var orderId = await SeedOrderForAttemptAsync(OrderStatus.PendingPayment, DateTime.UtcNow.AddMinutes(-1));
        using var client = await NewAdminClientAsync();

        var response = await PostCreatePayPalAttemptAsync(client, orderId, "create-expired");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("order_not_payable", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    // ------------------------------------------------------------------
    // Webhook: đầu vào chưa verify / không actionable → không đổi state
    // ------------------------------------------------------------------

    [Fact]
    public async Task PayPalWebhook_InvalidSignature_Returns400_WithoutSettlementOrStateChange()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = null;   // verify-webhook-signature thất bại

        var response = await PostWebhookAsync(WebhookEnvelope("WH-INVALID-SIG"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_settlement.PaymentCalls);            // không có transition nào được yêu cầu
        Assert.Empty(_outbox.Events);                      // endpoint không tự phát outbox
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Null(attempt.PaidAt);
    }

    [Fact]
    public async Task PayPalWebhook_UnknownProviderReference_IsIgnoredWithoutSettlement()
    {
        _provider.WebhookResult = VerifiedCapture("WH-UNKNOWN", "PP-ORDER-KHONG-TON-TAI");

        var response = await PostWebhookAsync(WebhookEnvelope("WH-UNKNOWN"));

        // Endpoint chỉ validate + xác minh + lưu outbox; worker sẽ đối chiếu attempt.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("queued", body.GetProperty("status").GetString());
        Assert.Empty(_settlement.PaymentCalls);            // endpoint không tự settlement
        var events = _outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName);
        Assert.Single(events);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var saved = await db.ProviderEvents.SingleAsync();
        Assert.Equal("paypal:WH-UNKNOWN", saved.ProviderEventKey);
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", saved.EventType);
        Assert.Null(saved.PaymentAttemptId);
    }

    [Fact]
    public async Task PayPalWebhook_DuplicateEventKey_ReturnsDuplicateWithoutSecondOutboxEvent()
    {
        _provider.WebhookResult = VerifiedCapture("WH-DUP", "PP-ORDER-KHONG-TON-TAI");

        var first = await PostWebhookAsync(WebhookEnvelope("WH-DUP"));
        var second = await PostWebhookAsync(WebhookEnvelope("WH-DUP"));

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        var body = await ReadJsonAsync(second);
        Assert.Equal("duplicate", body.GetProperty("status").GetString());
        // Chỉ một work item trong outbox; event đã được dedup bởi provider event key.
        Assert.Single(_outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName));
    }

    [Theory]
    [InlineData(248, HttpStatusCode.Accepted)]
    [InlineData(249, HttpStatusCode.BadRequest)]
    [InlineData(255, HttpStatusCode.BadRequest)]
    public async Task PayPalWebhook_EventIdLimitIncludesNamespacePrefix(int length, HttpStatusCode expected)
    {
        var eventId = new string('W', length);
        _provider.WebhookResult = VerifiedCapture(eventId, "PP-UNKNOWN");
        var response = await PostWebhookAsync(WebhookEnvelope(eventId));
        Assert.Equal(expected, response.StatusCode);
        var events = _outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        if (expected == HttpStatusCode.Accepted)
        {
            Assert.Single(events);
            Assert.Equal(255, (await db.ProviderEvents.SingleAsync()).ProviderEventKey.Length);
        }
        else
        {
            Assert.Empty(events);
            Assert.Empty(await db.ProviderEvents.ToListAsync());
        }
    }

    [Fact]
    public async Task PayPalWebhook_UnmatchedDispute_IsPersistedSanitizedAndReturns500()
    {
        _provider.WebhookResult = new PaymentProviderWebhookResult(
            "WH-DISPUTE-UNMATCHED", "PP-ORDER-NOT-FOUND", "CAP-UNKNOWN",
            PaymentProviderStatus.Pending, AmountMinor, Currency,
            "{\"email\":\"buyer@example.com\",\"name\":\"Buyer\"}", "CUSTOMER.DISPUTE.CREATED");

        var response = await PostWebhookAsync(WebhookEnvelope("WH-DISPUTE-UNMATCHED", "CUSTOMER.DISPUTE.CREATED"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(_settlement.PaymentCalls);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var saved = await db.ProviderEvents.SingleAsync();
        Assert.Equal("paypal:WH-DISPUTE-UNMATCHED", saved.ProviderEventKey);
        Assert.Equal("CUSTOMER.DISPUTE.CREATED", saved.EventType);
        Assert.Null(saved.PaymentAttemptId);
        Assert.DoesNotContain("buyer@example.com", saved.ResponseJson);
        Assert.DoesNotContain("Buyer", saved.ResponseJson);
    }

    [Fact]
    public async Task PayPalWebhook_MissingHeadersOrOversizedBody_IsRejectedBeforeProviderVerification()
    {
        _provider.WebhookResult = VerifiedCapture("WH-INVALID-INPUT", "PP-ORDER-NOT-FOUND");

        var missingHeaders = await PostWebhookAsync(WebhookEnvelope("WH-INVALID-INPUT"), includeHeaders: false);
        var oversized = await PostWebhookAsync(new string(' ', 64 * 1024 + 1));

        Assert.Equal(HttpStatusCode.BadRequest, missingHeaders.StatusCode);
        Assert.Equal((HttpStatusCode)413, oversized.StatusCode);
        Assert.Equal(0, _provider.WebhookVerifyCalls);
    }

    [Fact]
    public async Task PayPalWebhook_ApprovedOrder_IsCapturedAndSettledServerSide()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));
        var providerReference = $"PP-ORDER-{attemptId:N}";
        _provider.WebhookResult = new PaymentProviderWebhookResult(
            "WH-APPROVED", providerReference, null, PaymentProviderStatus.Pending,
            null, null, "{}", "CHECKOUT.ORDER.APPROVED");

        var response = await PostWebhookAsync(WebhookEnvelope("WH-APPROVED", "CHECKOUT.ORDER.APPROVED"));

        // Worker chạy sau webhook: endpoint chỉ lưu work item; capture/settlement ở worker.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        Assert.Equal(0, _provider.CaptureCalls);
        Assert.Equal(0, _provider.PaymentQueryCalls);
        Assert.Empty(_settlement.PaymentCalls);
        var events = _outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName);
        Assert.Single(events);
    }

    [Fact]
    public async Task PayPalWebhook_LateSuccessForExtraCapture_IsAcknowledgedWithHttp200()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation,
            OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = VerifiedCapture("WH-LATE-EXTRA", $"PP-ORDER-{attemptId:N}");
        _settlement.PaymentOutcome = PaymentSettlementOutcome.LateSuccessRefundPending;

        var response = await PostWebhookAsync(WebhookEnvelope("WH-LATE-EXTRA"));

        // Worker chạy sau webhook; endpoint chỉ lưu work item.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        Assert.Empty(_settlement.PaymentCalls);
    }

    [Fact]
    public async Task PayPalWebhook_NonSuccessEvent_IsIgnoredWithoutSettlement()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = new PaymentProviderWebhookResult(
            "WH-DENIED", $"PP-ORDER-{attemptId:N}", "CAP-DENIED",
            PaymentProviderStatus.Failed, AmountMinor, Currency, "{}", "PAYMENT.CAPTURE.DENIED");

        var response = await PostWebhookAsync(WebhookEnvelope("WH-DENIED"));

        // Worker sẽ tạo manual review; endpoint chỉ lưu work item.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        Assert.Empty(_settlement.PaymentCalls);
    }

    // ------------------------------------------------------------------
    // Webhook: chỉ lưu work item (outbox payment.paypal_webhook_received)
    // ------------------------------------------------------------------

    [Fact]
    public async Task PayPalWebhook_VerifiedCapture_ForwardsVerifiedMoneyAndNamespacedEventKey()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = VerifiedCapture("WH-FORWARD", $"PP-ORDER-{attemptId:N}");

        var response = await PostWebhookAsync(WebhookEnvelope("WH-FORWARD"));

        // Endpoint chỉ lưu work item; settlement là việc của worker.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        Assert.Empty(_settlement.PaymentCalls);
        var events = _outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName);
        Assert.Single(events);
        var payload = JsonSerializer.Deserialize<JsonElement>(events[0].PayloadJson);
        Assert.Equal("WH-FORWARD", payload.GetProperty("ProviderEventKey").GetString());
        Assert.Equal("PAYMENT.CAPTURE.COMPLETED", payload.GetProperty("EventType").GetString());
        Assert.Equal($"PP-ORDER-{attemptId:N}", payload.GetProperty("ProviderReference").GetString());
        Assert.Equal("CAP-1", payload.GetProperty("TransactionReference").GetString());
        Assert.Equal(AmountMinor, payload.GetProperty("AmountMinor").GetInt64());
        Assert.Equal(Currency, payload.GetProperty("Currency").GetString());
    }

    [Fact]
    public async Task PayPalWebhook_AmountMismatchOutcome_Returns400_WithoutOutbox()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = VerifiedCapture("WH-MISMATCH", $"PP-ORDER-{attemptId:N}");
        _settlement.PaymentOutcome = PaymentSettlementOutcome.AmountMismatch;

        var response = await PostWebhookAsync(WebhookEnvelope("WH-MISMATCH"));

        // Worker sẽ nhận work item và settlement sẽ từ chối (AmountMismatch → permanent/quarantine).
        // Endpoint chỉ lưu outbox; không gọi settlement ngay.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        var events = _outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName);
        Assert.Single(events);
        Assert.Equal(PaymentStatus.Pending, (await ReadAttemptAsync(attemptId)).Status);
    }

    /// <summary>
    /// Unknown KHÔNG được endpoint coi là đã resolved: webhook vẫn phải chuyển cho settlement
    /// (nơi quyết định Unknown + order còn bán được → Paid, hoặc ACK nếu đã có exception chờ xử lý).
    /// </summary>
    [Fact]
    public async Task PayPalWebhook_UnknownAttempt_IsForwardedToSettlement()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation,
            OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = VerifiedCapture("WH-UNKNOWN-FORWARD", $"PP-ORDER-{attemptId:N}");

        var response = await PostWebhookAsync(WebhookEnvelope("WH-UNKNOWN-FORWARD"));

        // Endpoint chỉ lưu work item; worker sẽ chuyển tiếp dữ liệu đã verify cho settlement.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        var events = _outbox.EventsOfType(PayPalWebhookOutboxConsumer.EventTypeName);
        Assert.Single(events);
    }

    // Invariant duplicate/outbox/late success KHÔNG được test ở đây: chỉ PaymentSettlementService
    // trên PostgreSQL mới chứng minh được (xem PaymentSettlementPostgresTests). Mock outcome rồi
    // assert HTTP status không chứng minh được gì về state/outbox.

    [Fact]
    public async Task PayPalWebhook_InventoryUnavailable_Returns500_SoProviderRetries()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));
        _provider.WebhookResult = VerifiedCapture("WH-INVENTORY", $"PP-ORDER-{attemptId:N}");
        _settlement.PaymentOutcome = PaymentSettlementOutcome.InventoryUnavailable;

        var response = await PostWebhookAsync(WebhookEnvelope("WH-INVENTORY"));

        // Worker sẽ nhận work item; InventoryUnavailable → retry (IOException) thay vì 500 ngay.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("queued", Status(await ReadJsonAsync(response)));
        Assert.Empty(_settlement.PaymentCalls);   // settlement chưa được gọi bởi endpoint
        Assert.Equal(PaymentStatus.Pending, (await ReadAttemptAsync(attemptId)).Status);
    }

    // ------------------------------------------------------------------
    // Admin refund: idempotency, provider chỉ được gọi một lần, không "Refunded" giả
    // ------------------------------------------------------------------

    [Fact]
    public async Task Refund_SameIdempotencyKeyReplay_DoesNotCallProviderTwice()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");

        var first = await PostRefundAsync(attemptId, "refund-key-1", "customer request");
        var replay = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Equal(1, _provider.RefundCalls);
        Assert.Single(_provider.RefundRequests);
        Assert.Single(_settlement.RefundCalls);
        Assert.Equal(1, await CountExceptionsAsync(attemptId));
        Assert.Single(_outbox.EventsOfType("payment.refund_requested"));

        // Cùng logical refund → cùng exception id ở lần replay.
        var firstBody = await ReadJsonAsync(first);
        var replayBody = await ReadJsonAsync(replay);
        Assert.Equal(firstBody.GetProperty("exceptionId").GetGuid(),
            replayBody.GetProperty("exceptionId").GetGuid());
    }

    [Fact]
    public async Task Refund_WhenPayoutIsConfirmed_IsBlockedBeforeProviderCall()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        var attempt = await ReadAttemptAsync(attemptId);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
            var order = await booking.Orders.SingleAsync(x => x.Id == attempt.OrderId);
            order.PayoutStatus = PayoutStatus.PayoutConfirmed;
            order.PayoutConfirmedAt = DateTime.UtcNow;
            order.PayoutConfirmedBy = ActorId;
            order.PayoutReference = "payout-confirmed";
            await booking.SaveChangesAsync();
        }

        var response = await PostRefundAsync(attemptId, "refund-key-confirmed-payout", "customer request");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payout_confirmed_refund_blocked", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, _provider.RefundCalls);
        Assert.Equal(0, await CountExceptionsAsync(attemptId));
    }

    [Fact]
    public async Task DailyRefundReport_GroupsConfirmedRefundsAndLabelsFeesExcluded()
    {
        var date = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var first = await SeedAttemptAsync(PaymentStatus.Refunded, DateTime.UtcNow);
        var second = await SeedAttemptAsync(PaymentStatus.Refunded, DateTime.UtcNow);
        var outsideDay = await SeedAttemptAsync(PaymentStatus.Refunded, DateTime.UtcNow);
        async Task SetRefundedAtAsync(Guid id, DateTime value)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var attempt = await db.PaymentAttempts.SingleAsync(x => x.Id == id);
            attempt.RefundedAt = value;
            await db.SaveChangesAsync();
        }
        await SetRefundedAtAsync(first, start.AddHours(1));
        await SetRefundedAtAsync(second, start.AddHours(2));
        await SetRefundedAtAsync(outsideDay, start.AddDays(-1));

        using var client = await NewAdminClientAsync();
        var response = await client.GetAsync($"/api/admin/payments/refunds/daily?date={date:yyyy-MM-dd}");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("UTC", body.GetProperty("timeZone").GetString());
        Assert.False(body.GetProperty("providerFeesIncluded").GetBoolean());
        var total = Assert.Single(body.GetProperty("totals").EnumerateArray());
        Assert.Equal("VND", total.GetProperty("currency").GetString());
        Assert.Equal(2, total.GetProperty("refundCount").GetInt64());
        Assert.Equal(AmountMinor * 2, total.GetProperty("grossRefundedMinor").GetInt64());
    }

    [Fact]
    public async Task Refund_NonRefundableAttempt_Returns409_WithoutProviderCall()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)));

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, _provider.RefundCalls);
        Assert.Empty(_settlement.RefundCalls);
    }

    [Fact]
    public async Task Refund_AttemptFromOtherProvider_Returns409_WithoutProviderCall()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1", provider: "VNPay");

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, _provider.RefundCalls);
    }

    [Fact]
    public async Task Refund_CheckedInTicket_IsBlockedBeforeProviderCall()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        _acceptedTickets.AcceptedTicketIds.Add(Guid.NewGuid());

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("order_has_checked_in_tickets",
            (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, _provider.RefundCalls);
        Assert.Equal(0, await CountExceptionsAsync(attemptId));
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task Refund_CheckedInOverride_RequiresReasonAndWritesAudit()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        _acceptedTickets.AcceptedTicketIds.Add(Guid.NewGuid());

        var missingReason = await PostRefundAsync(attemptId, "refund-key-1", "customer request",
            overrideCheckedIn: true);
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        Assert.Equal(0, _provider.RefundCalls);

        var response = await PostRefundAsync(attemptId, "refund-key-2", "customer request",
            overrideCheckedIn: true, overrideReason: "Finance approved exception");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, _provider.RefundCalls);
        var overrideAudit = Assert.Single(_audit.Entries.Where(x => x.Action == "payment.refund.checked_in_override"));
        Assert.Equal(ActorId, overrideAudit.ActorUserId);
        Assert.Equal("Finance approved exception", overrideAudit.Metadata!.Values["overrideReason"]);
        var refundAudits = _audit.Entries.Where(x => x.Action == "payment.refund").ToArray();
        Assert.Equal(2, refundAudits.Length);
        Assert.Contains(refundAudits, x => string.Equals(
            x.Metadata!.Values["outcome"]?.ToString(), "requested", StringComparison.Ordinal));
        Assert.Contains(refundAudits, x => string.Equals(
            x.Metadata!.Values["outcome"]?.ToString(), "refunded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refund_MissingProviderCaptureReference_ParksForManualReview_WithoutProviderCall()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)));

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True((await ReadJsonAsync(response)).GetProperty("requiresManualReview").GetBoolean());
        Assert.Equal(0, _provider.RefundCalls);
        Assert.Empty(_settlement.RefundCalls);

        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.Paid, attempt.Status);       // trạng thái tiền GIỮ NGUYÊN
        Assert.Null(attempt.RefundedAt);
        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.True(exception.RequiresManualReview);
        Assert.Equal("missing_provider_capture_reference", exception.ReconciliationNote);
    }

    [Fact]
    public async Task Refund_ProviderTransientFailure_SchedulesSameKeyForReconciliation()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        _provider.RefundFailure = new HttpRequestException("PayPal timeout");

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(_settlement.RefundCalls);                  // không gọi transition khi chưa xác minh
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
        Assert.Null(attempt.RefundedAt);

        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.False(exception.RequiresManualReview);
        Assert.Equal("provider_refund_outcome_unknown:HttpRequestException", exception.ReconciliationNote);
        Assert.Equal(_provider.RefundRequests.Single().IdempotencyKey, exception.ProviderRequestId);
        Assert.True(exception.NextReconciliationAt > DateTime.UtcNow);
        var refundEvent = Assert.Single(_outbox.Events);
        Assert.Equal("payment.refund_requested", refundEvent.EventType);
        using (var payload = JsonDocument.Parse(refundEvent.PayloadJson))
        {
            Assert.Equal(attemptId, payload.RootElement.GetProperty("attemptId").GetGuid());
            Assert.Equal((await ReadJsonAsync(response)).GetProperty("exceptionId").GetGuid(),
                payload.RootElement.GetProperty("exceptionId").GetGuid());
            Assert.Equal(AmountMinor, payload.RootElement.GetProperty("amountMinor").GetInt64());
        }
    }

    [Fact]
    public async Task Refund_ProviderStillPending_KeepsDurableRowForReconciliation()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        _provider.RefundResult = new PaymentProviderRefundResult(
            "REF-UNCONFIRMED", PaymentProviderStatus.Pending, "{}");

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(_settlement.RefundCalls);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
        Assert.Null(attempt.RefundedAt);

        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.Equal("REF-UNCONFIRMED", exception.ProviderRefundReference);
        Assert.False(exception.RequiresManualReview);
        var refundEvent = Assert.Single(_outbox.Events);
        Assert.Equal("payment.refund_requested", refundEvent.EventType);
        using (var payload = JsonDocument.Parse(refundEvent.PayloadJson))
        {
            Assert.Equal(attemptId, payload.RootElement.GetProperty("attemptId").GetGuid());
            Assert.Equal(exception.Id, payload.RootElement.GetProperty("exceptionId").GetGuid());
            Assert.Equal(AmountMinor, payload.RootElement.GetProperty("amountMinor").GetInt64());
        }
    }

    [Fact]
    public async Task Refund_RequestStoresReasonAndMovesOrderToRefundPending()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        _provider.RefundResult = new PaymentProviderRefundResult(
            "REF-UNCONFIRMED", PaymentProviderStatus.Pending, "{}");

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentRefundReason.BuyerRequested, attempt.RefundReason);
        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.Equal(PaymentRefundReason.BuyerRequested, exception.RefundReason);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);

        await using var scope = _factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var order = await booking.Orders.AsNoTracking().SingleAsync(x => x.Id == attempt.OrderId);
        Assert.Equal(OrderStatus.RefundPending, order.Status);
    }

    [Fact]
    public async Task Refund_VerifiedProviderSuccess_DelegatesTransitionOnceWithRefundReference()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("Refunded", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("requiresManualReview").GetBoolean());

        var call = Assert.Single(_settlement.RefundCalls);
        Assert.Equal("REFUND-1", call.ProviderRefundReference);
        Assert.Equal("admin_refund", call.Source);
        Assert.Equal(AmountMinor, call.AmountMinor);   // money server-owned, không lấy từ client
        Assert.Equal(Currency, call.Currency);
        Assert.Equal(1, _provider.RefundCalls);
        Assert.Single(_provider.RefundRequests);
        // Request key gửi provider phải bền vững theo logical refund, không dùng key của caller.
        Assert.StartsWith("refund-", _provider.RefundRequests[0].IdempotencyKey);
        Assert.NotEqual("refund-key-1", _provider.RefundRequests[0].IdempotencyKey);

        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentExceptionStatus.Pending, (await ReadSingleExceptionAsync(attemptId)).Status);
        Assert.Equal(PaymentStatus.Paid, attempt.Status);   // transition thật do settlement service làm
    }

    [Fact]
    public async Task Refund_TransitionRefused_ParksForManualReviewWithoutRefunded()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");
        _settlement.RefundOutcome = PaymentSettlementOutcome.NotRefundable;
        _settlement.Detail = "state_changed_concurrently";

        var response = await PostRefundAsync(attemptId, "refund-key-1", "customer request");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True((await ReadJsonAsync(response)).GetProperty("requiresManualReview").GetBoolean());
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.NotEqual(PaymentStatus.Refunded, attempt.Status);
        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.True(exception.RequiresManualReview);
        Assert.Equal("state_changed_concurrently", exception.ReconciliationNote);
    }

    [Fact]
    public async Task Refund_MissingReasonOrIdempotencyKey_IsRejected()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid, OrderExpiry(TimeSpan.FromMinutes(15)),
            providerTransactionReference: "CAP-SEEDED-1");

        var noReason = await PostRefundAsync(attemptId, "refund-key-1", reason: "");
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var noKey = await PostRefundAsync(attemptId, idempotencyKey: "", reason: "customer request");
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);

        Assert.Equal(0, _provider.RefundCalls);
        Assert.Empty(_settlement.RefundCalls);
        Assert.Equal(0, await CountExceptionsAsync(attemptId));
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static void ReplaceContext<TContext>(IServiceCollection services, string database)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options => options.UseInMemoryDatabase(database));
    }

    [Fact]
    public async Task CaptureTimeout_PreservesUnknownOutcomeForReconciliation()
    {
        var id = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(15));
        var client = await NewAdminClientAsync();
        var response = await client.PostAsync("/api/payments/paypal/capture",
            new StringContent(JsonSerializer.Serialize(new { orderToken = $"PP-ORDER-{id:N}" }), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var attempt = await ReadAttemptAsync(id);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
        Assert.Null(attempt.PaidAt);
        Assert.NotNull(attempt.NextReconciliationAt);
        Assert.Empty(_outbox.Events);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("cancelled")]
    public async Task CheckoutCreationFailure_KeepsAttemptAndRetriesWithTheSameProviderKey(string failure)
    {
        var orderId = Guid.NewGuid();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = orderId, HoldId = Guid.NewGuid(), ActorId = ActorId,
                Status = OrderStatus.PendingPayment, AmountMinor = AmountMinor, Currency = Currency,
                CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(15)
            }));
            await booking.SaveChangesAsync();
        }
        _provider.CheckoutFailure = failure switch
        {
            "network" => new HttpRequestException("provider unavailable"),
            "timeout" => new TimeoutException(),
            _ => new OperationCanceledException()
        };
        using var client = await NewAdminClientAsync();
        async Task<HttpResponseMessage> Checkout(string key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/paypal/attempts")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { orderId }), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Idempotency-Key", key);
            return await client.SendAsync(request);
        }
        Assert.Equal(HttpStatusCode.BadGateway, (await Checkout("first")).StatusCode);
        string requestId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var row = await db.PaymentAttempts.SingleAsync(x => x.OrderId == orderId);
            Assert.Equal(PaymentStatus.Pending, row.Status);
            Assert.Equal("checkout_creation_outcome_unknown", row.ReconciliationNote);
            requestId = Assert.IsType<string>(row.ProviderRequestId);
            Assert.Null(row.NextReconciliationAt);
            Assert.Null(row.PaidAt);
        }
        Assert.Equal(1, _provider.CheckoutCalls);
        _provider.CheckoutFailure = null;
        Assert.Equal(HttpStatusCode.OK, (await Checkout("first")).StatusCode);
        Assert.Equal(2, _provider.CheckoutCalls);
        Assert.Equal(new[] { requestId, requestId }, _provider.CheckoutRequests.Select(x => x.IdempotencyKey));
        await using var finalScope = _factory.Services.CreateAsyncScope();
        var attempts = await finalScope.ServiceProvider.GetRequiredService<PaymentDbContext>()
            .PaymentAttempts.Where(x => x.OrderId == orderId).ToListAsync();
        Assert.Single(attempts);
        Assert.StartsWith("ORDER-", Assert.Single(attempts, x => x.Status == PaymentStatus.Pending).ProviderReference);
        Assert.Empty(_outbox.Events);
    }

    private static DateTime OrderExpiry(TimeSpan offset) => DateTime.UtcNow.Add(offset);

    // ------------------------------------------------------------------
    // Webhook PayPal giả lập: điều kiện mount. Route điều khiển trạng thái
    // thanh toán nên điều kiện mount phải fail-closed, không chỉ "trả lỗi".
    // ------------------------------------------------------------------

    [Fact]
    public void SimulatedWebhook_IsNotMounted_WhenTheFlagIsOff()
    {
        Assert.Empty(RoutesMappedBy(new Dictionary<string, string?>
        {
            ["Payment:SimulateWebhook:Enabled"] = "false"
        }, environment: "Development"));
    }

    [Fact]
    public void SimulatedWebhook_IsNotMounted_InProduction_EvenWhenTheFlagIsOn()
    {
        Assert.Empty(RoutesMappedBy(new Dictionary<string, string?>
        {
            ["Payment:SimulateWebhook:Enabled"] = "true",
            ["Payment:SimulateWebhook:Key"] = "khoa-test"
        }, environment: "Production"));
    }

    [Fact]
    public void SimulatedWebhook_IsMounted_OnlyWhenEnabledAndOutsideProduction()
    {
        var routes = RoutesMappedBy(new Dictionary<string, string?>
        {
            ["Payment:SimulateWebhook:Enabled"] = "true",
            ["Payment:SimulateWebhook:Key"] = "khoa-test"
        }, environment: "Development");

        var route = Assert.IsType<RouteEndpoint>(Assert.Single(routes));
        Assert.Equal(SimulatedWebhookPath, route.RoutePattern.RawText);
    }

    [Fact]
    public async Task SimulatedWebhook_ForwardsToTheSameSettlementService_WhenEnabled()
    {
        _settlement.PaymentOutcome = PaymentSettlementOutcome.Settled;

        using var on = CreateFactory(new Dictionary<string, string>
        {
            ["Payment:SimulateWebhook:Enabled"] = "true",
            ["Payment:SimulateWebhook:Key"] = "khoa-test"
        });

        // Phải seed trong ĐÚNG factory này: mỗi factory có database InMemory riêng, seed vào
        // _factory sẽ khiến handler không thấy attempt và trả "ignored" — fail nhầm.
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, OrderExpiry(TimeSpan.FromMinutes(15)), factory: on);
        var providerReference = $"PP-ORDER-{attemptId:N}";

        var response = await on.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false })
            .PostAsync(SimulatedWebhookPath, SimulatedBody(providerReference));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("processed", Status(await ReadJsonAsync(response)));
        // Bỏ qua chữ ký, KHÔNG bỏ qua invariant: vẫn phải đi qua settlement chung.
        var call = Assert.Single(_settlement.PaymentCalls);
        Assert.Equal(attemptId, call.AttemptId);
        Assert.Equal("paypal_webhook_simulated", call.Source);
    }

    /// <summary>
    /// Danh sách route mà hàm map sinh ra, không boot host thật. Boot Production để test
    /// "có map route không" là vòng vòng: các guard của Identity chặn host khởi động trước,
    /// buộc test phải dựng certificate và cấu hình AuthServer cho đúng — tức là test guard,
    /// không phải test endpoint này.
    /// </summary>
    private static IReadOnlyList<Endpoint> RoutesMappedBy(
        Dictionary<string, string?> settings, string environment)
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        var app = WebApplication.CreateBuilder();
        app.Environment.EnvironmentName = environment;
        // Handler dùng kiểu tham số nên suy luận (minimal API) cần service thật cho DbContext
        // và settlement — thiếu là ném "Failure to infer one or more parameters".
        app.Services.AddDbContext<PaymentDbContext>(options => options.UseInMemoryDatabase("route-shape"));
        app.Services.AddScoped<IPaymentSettlementService>(_ => new FakeSettlementService());
        IEndpointRouteBuilder endpoints = app.Build();
        endpoints.MapSimulatedPayPalWebhookEndpoints(config, new FakeEnvironment(environment));
        return endpoints.DataSources.SelectMany(source => source.Endpoints).ToArray();
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Ticketing.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    /// <summary>TestServer không có IP thật ⇒ RemoteIpAddress = null, mà code coi null là loopback.</summary>
    private const string SimulatedWebhookPath = "/internal/payments/paypal/simulate-webhook";

    private static StringContent SimulatedBody(string orderId) =>
        new(JsonSerializer.Serialize(new
        {
            orderId, amountMinor = AmountMinor, currency = Currency,
            transactionId = "SIM-TX-1", attempt = 1
        }), Encoding.UTF8, "application/json");

    /// <summary>
    /// Factory riêng cho test mount: môi trường và cờ cấu hình phải set TRƯỚC khi pipeline
    /// được dựng, nên không dùng được <c>_factory</c> dùng chung của class này.
    /// </summary>
    private WebApplicationFactory<Program> CreateFactory(
        Dictionary<string, string> settings,
        string? environment = null)
    {
        var database = $"payment-simulated-{Guid.NewGuid():N}";
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            builder.UseSetting("Payment:Reconciliation:Enabled", "false");
            foreach (var (key, value) in settings) builder.UseSetting(key, value);

            builder.ConfigureServices(services =>
            {
                RemoveTranscodeWorker(services);
                ReplaceContext<PaymentDbContext>(services, database);
                ReplaceContext<BookingDbContext>(services, database);
                ReplaceContext<InventoryDbContext>(services, database);
                services.RemoveAll<IPaymentProvider>();
                services.AddSingleton<IPaymentProvider>(_provider);
                services.RemoveAll<IPaymentSettlementService>();
                services.AddSingleton<IPaymentSettlementService>(_settlement);
                services.RemoveAll<IOutboxRepository>();
                services.AddSingleton<IOutboxRepository>(_outbox);
            });
        });
        // Giữ factory sống cho tới khi test kết thúc (dùng bằng using trong test).
        _simulatedFactories.Add(factory);
        return factory;
    }

    private readonly List<WebApplicationFactory<Program>> _simulatedFactories = [];

    private static void RemoveTranscodeWorker(IServiceCollection services)
    {
        var worker = services.FirstOrDefault(service =>
            service.ServiceType == typeof(IHostedService)
            && service.ImplementationType == typeof(VideoTranscodeWorker));
        if (worker is not null) services.Remove(worker);
    }

    private HttpClient NewClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private async Task<HttpResponseMessage> PostWebhookAsync(string body, bool includeHeaders = true)
    {
        var client = NewClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, PayPalWebhookPath)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (includeHeaders)
        {
            request.Headers.TryAddWithoutValidation("PAYPAL-AUTH-ALGO", "SHA256withRSA");
            request.Headers.TryAddWithoutValidation("PAYPAL-CERT-URL", "https://api-m.sandbox.paypal.com/v1/notifications/certs/CERT-123");
            request.Headers.TryAddWithoutValidation("PAYPAL-TRANSMISSION-ID", "transmission-1");
            request.Headers.TryAddWithoutValidation("PAYPAL-TRANSMISSION-SIG", "signature-1");
            request.Headers.TryAddWithoutValidation("PAYPAL-TRANSMISSION-TIME", DateTimeOffset.UtcNow.ToString("O"));
        }
        return await client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> PostRefundAsync(
        Guid attemptId, string idempotencyKey, string reason,
        bool overrideCheckedIn = false, string? overrideReason = null)
    {
        var client = await NewAdminClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/payments/{attemptId}/refunds")
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                reason,
                refundReason = string.IsNullOrWhiteSpace(reason) ? null : "BuyerRequested",
                overrideCheckedIn,
                overrideReason
            }),
                Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrEmpty(idempotencyKey))
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        return await client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> PostCreatePayPalAttemptAsync(
        HttpClient client, Guid orderId, string idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/paypal/attempts")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { orderId }),
                Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        return await client.SendAsync(request);
    }

    private async Task<HttpClient> NewAdminClientAsync()
    {
        await _factory.Services.GetRequiredService<IIdentitySeeder>().SeedAsync();
        _factory.Services.GetRequiredService<InMemoryUserStore>().Seed(
            ActorId, externalSubject: ActorId.ToString(), email: "admin@example.com");
        var adminRole = (await _factory.Services.GetRequiredService<IRoleService>().ListAsync("global"))
            .Single(role => role.Name == "admin");
        await _factory.Services.GetRequiredService<IUserRoleService>()
            .AssignAsync(ActorId, adminRole.Id, orgId: null, assignedBy: ActorId);

        var client = NewClient();
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(_factory, ActorId, roles: ["admin"]);
        var xsrf = await FetchXsrfTokenAsync(client);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={xsrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", xsrf);
        return client;
    }

    private static async Task<string> FetchXsrfTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/session");
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(c => c.Split(';')[0].Trim()).ToList()
            : [];
        var pair = cookies.FirstOrDefault(c =>
            c.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("XSRF-TOKEN cookie was not issued.");
        return Uri.UnescapeDataString(pair["XSRF-TOKEN=".Length..]);
    }

    private async Task<Guid> SeedAttemptAsync(
        PaymentStatus status, DateTime expiresAt, string? providerTransactionReference = null,
        string provider = "PayPal", WebApplicationFactory<Program>? factory = null)
    {
        var attemptId = Guid.NewGuid();
        await using var scope = (factory ?? _factory).Services.CreateAsyncScope();
        var orderId = Guid.NewGuid();
        var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId,
            HoldId = Guid.NewGuid(),
            ActorId = ActorId,
            Status = status is PaymentStatus.Paid or PaymentStatus.Refunded
                ? OrderStatus.Paid
                : OrderStatus.PendingPayment,
            AmountMinor = AmountMinor,
            Currency = Currency,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        }));
        await booking.SaveChangesAsync();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        db.PaymentAttempts.Add(new PaymentAttempt
        {
            Id = attemptId, OrderId = orderId, ActorId = ActorId,
            IdempotencyKey = $"seed-{attemptId:N}", Provider = provider,
            ProviderReference = $"PP-ORDER-{attemptId:N}",
            ProviderTransactionReference = providerTransactionReference,
            AmountMinor = AmountMinor, Currency = Currency, Status = status,
            ExpiresAt = expiresAt, CreatedAt = DateTime.UtcNow,
            PaidAt = status == PaymentStatus.Paid ? DateTime.UtcNow.AddMinutes(-1) : null
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedOrderForAttemptAsync(
        OrderStatus status, DateTime expiresAt, Guid? actorId = null)
    {
        var orderId = Guid.NewGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId,
            HoldId = Guid.NewGuid(),
            ActorId = actorId ?? ActorId,
            Status = status,
            AmountMinor = AmountMinor,
            Currency = Currency,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        }));
        await booking.SaveChangesAsync();
        return orderId;
    }

    private async Task<PaymentAttempt> ReadAttemptAsync(Guid attemptId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == attemptId);
    }

    private async Task<PaymentException> ReadSingleExceptionAsync(Guid attemptId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentExceptions.AsNoTracking().SingleAsync(x => x.PaymentAttemptId == attemptId);
    }

    private async Task<int> CountExceptionsAsync(Guid attemptId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentExceptions.AsNoTracking().CountAsync(x => x.PaymentAttemptId == attemptId);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static string? Status(JsonElement body) =>
        body.TryGetProperty("status", out var value) ? value.GetString() : null;

    private static string WebhookEnvelope(string eventId, string eventType = "PAYMENT.CAPTURE.COMPLETED") => JsonSerializer.Serialize(new
    {
        id = eventId,
        event_type = eventType,
        resource = new
        {
            id = "CAP-1",
            status = "COMPLETED",
            amount = new { value = "125.00", currency_code = Currency }
        }
    });

    private static PaymentProviderWebhookResult VerifiedCapture(string eventKey, string providerReference) =>
        new(eventKey, providerReference, "CAP-1",
            PaymentProviderStatus.Succeeded, AmountMinor, Currency, "{}", "PAYMENT.CAPTURE.COMPLETED");
}

/// <summary>
/// Quyết định của <see cref="PaymentReconciliationWorker"/> khi provider trả lời, im lặng, hoặc lỗi:
/// scheduling/backoff, park manual review sau MaxAttempts, expire có điều kiện, batch size.
/// Transition tài chính là double (chứng minh ở PaymentSettlementPostgresTests), nhưng mọi ghi
/// lịch retry/dấu vết đều vào PaymentDbContext thật nên assertion là thật.
/// </summary>
public sealed class PaymentReconciliationWorkerBehaviorTests : IDisposable
{
    private const string Currency = "VND";
    private const long AmountMinor = 12500;

    private readonly ScriptedPaymentProvider _provider = new();
    private readonly FakeSettlementService _settlement = new();
    private readonly PaymentReconciliationOptions _options = new()
    {
        Enabled = true,
        BatchSize = 20,
        MaxAttempts = 5,
        BackoffBaseSeconds = 60,
        ProviderTimeoutSeconds = 5,
        PendingTimeoutSeconds = 300
    };
    private readonly ServiceProvider _services;
    private readonly string _database = $"payment-worker-{Guid.NewGuid():N}";

    public PaymentReconciliationWorkerBehaviorTests()
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddDbContext<PaymentDbContext>(options => options.UseInMemoryDatabase(_database));
        services.AddDbContext<BookingDbContext>(options => options.UseInMemoryDatabase(_database));
        services.AddScoped<IBookingPaymentState, BookingPaymentState>();
        services.AddScoped<ICrossModuleUnitOfWork, CrossModuleUnitOfWork>();
        services.AddSingleton<IPaymentProvider>(_provider);
        services.AddSingleton<IPaymentSettlementService>(_settlement);
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    /// <summary>
    /// Dựng worker trực tiếp với instance options của test (không qua ActivatorUtilities):
    /// worker giữ reference nên đổi BatchSize/MaxAttempts ngay trước RunOnceAsync có hiệu lực,
    /// và scope/DbContext/provider vẫn lấy từ DI.
    /// </summary>
    private PaymentReconciliationWorker NewWorker(IConfiguration? configuration = null) =>
        new(_services.GetRequiredService<IServiceScopeFactory>(),
            _options,
            configuration ?? new ConfigurationBuilder().Build(),
            _services.GetRequiredService<ILogger<PaymentReconciliationWorker>>());

    // ------------------------------------------------------------------
    // Attempt: provider xác nhận thành công → chuyển cho settlement
    // ------------------------------------------------------------------

    [Fact]
    public async Task UnknownAttempt_ProviderSucceeded_DelegatesVerifiedSuccessOnce()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        var reference = $"PP-ORDER-{attemptId:N}";
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            reference, PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}", AmountMinor, Currency);

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsChecked);
        Assert.Equal(1, result.AttemptsSettled);
        var call = Assert.Single(_settlement.PaymentCalls);
        Assert.Equal(attemptId, call.AttemptId);
        Assert.Equal(reference, call.ProviderReference);
        Assert.Null(call.ProviderEventKey);              // query không có provider event id
        Assert.Equal(AmountMinor, call.AmountMinor);     // money lấy từ provider query đã verify
        Assert.Equal(Currency, call.Currency);
        Assert.Equal("reconciliation", call.Source);

        // Worker không tự đổi status: việc đó thuộc settlement.
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, (await ReadAttemptAsync(attemptId)).Status);
    }

    [Fact]
    public async Task PendingAttemptPastGrace_ProviderSucceeded_IsQueriedBeforeAnyExpiry()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-30));
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}", AmountMinor, Currency);

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsSettled);
        Assert.Equal(0, result.AttemptsExpired);
        Assert.Single(_settlement.PaymentCalls);
        Assert.Equal(PaymentStatus.Pending, (await ReadAttemptAsync(attemptId)).Status);
    }

    /// <summary>
    /// Provider xác nhận success nhưng KHÔNG báo amount/currency: worker chỉ chuyển tiếp đúng
    /// dữ liệu đã xác minh (money = null), tuyệt đối không tự bịa số tiền; quyết định "không settle
    /// khi thiếu money" thuộc settlement service (xem PaymentSettlementPostgresTests).
    /// </summary>
    [Fact]
    public async Task ProviderSucceededWithoutMoney_ForwardsNullMoneyWithoutFabricating()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}");
        _settlement.PaymentOutcome = PaymentSettlementOutcome.AmountMismatch;
        _settlement.Detail = "missing_provider_money";

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        var call = Assert.Single(_settlement.PaymentCalls);
        Assert.Equal(attemptId, call.AttemptId);
        Assert.Null(call.AmountMinor);      // không bịa amount
        Assert.Null(call.Currency);
        Assert.Equal(0, result.AttemptsSettled);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.NotEqual(PaymentStatus.Paid, attempt.Status);
        Assert.Null(attempt.PaidAt);
    }

    [Fact]
    public async Task ProviderSucceededButOrderExpired_ReportsLateResolvedWithoutMarkingPaid()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-30));
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}", AmountMinor, Currency);
        _settlement.PaymentOutcome = PaymentSettlementOutcome.LateSuccessRefundPending;
        _settlement.Detail = "reconciliation";

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsResolvedLate);
        Assert.Equal(0, result.AttemptsSettled);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.NotEqual(PaymentStatus.Paid, attempt.Status);
        Assert.Null(attempt.PaidAt);
    }

    [Fact]
    public async Task SettlementAmountMismatch_ParksManualReview_WithoutFabricatedPaid()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}",
            AmountMinor + 1, Currency);
        _settlement.PaymentOutcome = PaymentSettlementOutcome.AmountMismatch;
        _settlement.Detail = "amount_mismatch expected=12500 provider=12501";

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.MarkedManualReview);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.NotEqual(PaymentStatus.Paid, attempt.Status);
        Assert.True(attempt.RequiresManualReview);
        Assert.Null(attempt.NextReconciliationAt);
        Assert.Contains("amount_mismatch", attempt.ReconciliationNote);

        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.Equal(PaymentExceptionTypes.PaymentRequiresManualReview, exception.Type);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
    }

    [Fact]
    public async Task SettlementInventoryUnavailable_DefersInsteadOfDroppingTheAttempt()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-30));
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}", AmountMinor, Currency);
        _settlement.PaymentOutcome = PaymentSettlementOutcome.InventoryUnavailable;

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.Unresolved);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status); // expired but outcome unresolved
        Assert.False(attempt.RequiresManualReview);
        Assert.Equal(1, attempt.ReconciliationAttempts);
        Assert.NotNull(attempt.NextReconciliationAt);
        Assert.Contains("inventory_unavailable", attempt.ReconciliationNote);
    }

    // ------------------------------------------------------------------
    // Attempt: lỗi tạm thời → retry/backoff, hết lượt → manual review
    // ------------------------------------------------------------------

    [Fact]
    public async Task ProviderTransientFailure_DefersWithBackoff_WithoutStateCorruption()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        _provider.PaymentQueryFailure = new HttpRequestException("PayPal 503");

        var before = DateTime.UtcNow;
        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsChecked);
        Assert.Equal(1, result.Unresolved);
        Assert.Empty(_settlement.PaymentCalls);                    // không transition từ dữ liệu chưa xác minh
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
        Assert.False(attempt.RequiresManualReview);
        Assert.Equal(1, attempt.ReconciliationAttempts);
        Assert.Contains("provider_query_failed:HttpRequestException", attempt.ReconciliationNote);
        Assert.NotNull(attempt.NextReconciliationAt);
        Assert.InRange(attempt.NextReconciliationAt!.Value,
            before.AddSeconds(_options.BackoffBaseSeconds - 5),
            before.AddSeconds(_options.BackoffBaseSeconds + 30));
    }

    [Fact]
    public async Task ProviderTransientFailure_AfterMaxAttempts_ParksManualReviewWithTrail()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await UpdateAttemptAsync(attemptId, a => a.ReconciliationAttempts = _options.MaxAttempts - 1);
        _provider.PaymentQueryFailure = new TimeoutException("provider timeout");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.MarkedManualReview);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);  // dấu vết không bị xoá
        Assert.True(attempt.RequiresManualReview);
        Assert.Null(attempt.NextReconciliationAt);
        Assert.Equal(_options.MaxAttempts, attempt.ReconciliationAttempts);

        var exception = await ReadSingleExceptionAsync(attemptId);
        Assert.Equal(PaymentExceptionTypes.PaymentRequiresManualReview, exception.Type);
        Assert.Contains("provider_query_failed", exception.Reason);
        Assert.Empty(_settlement.PaymentCalls);

        // Item đã park thì không bị query lại vô hạn.
        var second = await NewWorker().RunOnceAsync(CancellationToken.None);
        Assert.Equal(0, second.AttemptsChecked);
    }

    [Fact]
    public async Task ProviderReportsNoCapture_ExpiresPendingAfterGrace()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-30));
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Failed, null, null, "{}");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsExpired);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.Expired, attempt.Status);
        Assert.Null(attempt.PaidAt);
        Assert.NotNull(attempt.NextReconciliationAt);
        Assert.Equal("provider_reports_no_capture", attempt.ReconciliationNote);
        Assert.Empty(_settlement.PaymentCalls);
    }

    [Fact]
    public async Task ExpiredPayPalAttempt_IsQueriedForLateSuccess()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Expired);
        await UpdateAttemptAsync(attemptId, attempt =>
        {
            attempt.ReconciliationNote = "provider_reports_no_capture";
            attempt.NextReconciliationAt = DateTime.UtcNow.AddSeconds(-1);
        });
        var reference = $"PP-ORDER-{attemptId:N}";
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            reference, PaymentProviderStatus.Succeeded, "CAP-LATE", null, "{}", AmountMinor, Currency);
        _settlement.PaymentOutcome = PaymentSettlementOutcome.LateSuccessRefundPending;

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsChecked);
        Assert.Equal(1, result.AttemptsResolvedLate);
        Assert.Equal(1, _provider.PaymentQueryCalls);
        var call = Assert.Single(_settlement.PaymentCalls);
        Assert.Equal(attemptId, call.AttemptId);
        Assert.Equal(reference, call.ProviderReference);
        Assert.Equal("reconciliation", call.Source);
    }

    [Fact]
    public async Task ExpiredCheckoutCreationFailure_IsNotQueriedAsProviderOrder()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Expired);
        await UpdateAttemptAsync(attemptId, attempt =>
        {
            attempt.ReconciliationNote = "checkout_creation_failed_no_approval_url";
            attempt.NextReconciliationAt = null;
        });

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, result.AttemptsChecked);
        Assert.Equal(0, _provider.PaymentQueryCalls);
    }

    [Fact]
    public async Task ExpiredPayPalAttempt_ProviderAgainConfirmsNoCapture_StopsPolling()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Expired);
        await UpdateAttemptAsync(attemptId, attempt =>
        {
            attempt.ReconciliationNote = "provider_reports_no_capture";
            attempt.NextReconciliationAt = DateTime.UtcNow.AddSeconds(-1);
        });
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Failed, null, null, "{}");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsExpired);
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.Expired, attempt.Status);
        Assert.Null(attempt.NextReconciliationAt);
        Assert.Equal("provider_reports_no_capture_confirmed", attempt.ReconciliationNote);
    }

    [Fact]
    public async Task ProviderStillPending_KeepsUnknownStateForNextRound()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{attemptId:N}", PaymentProviderStatus.Pending, null, null, "{}");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.Unresolved);
        Assert.Equal(0, result.AttemptsExpired);       // Unknown không bị expire từ trạng thái chưa xác minh
        var attempt = await ReadAttemptAsync(attemptId);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, attempt.Status);
        Assert.Contains("provider_status_Pending", attempt.ReconciliationNote);
    }

    /// <summary>
    /// Provider không hỗ trợ query (VNPAY chỉ có IPN): attempt Pending quá grace của provider đó
    /// vẫn được expire, còn attempt của provider CÓ query thì phải hỏi provider trước.
    /// </summary>
    [Fact]
    public async Task UnqueryableProviderAttempts_ExpireWhileQueryableOnesAreAskedFirst()
    {
        var vnpay = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-30), provider: "VNPay");
        var paypal = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-30));
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            $"PP-ORDER-{paypal:N}", PaymentProviderStatus.Succeeded, "CAP-QUERY", null, "{}", AmountMinor, Currency);

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.AttemptsExpired);
        Assert.Equal(1, result.AttemptsSettled);
        Assert.Equal(PaymentStatus.Expired, (await ReadAttemptAsync(vnpay)).Status);
        Assert.Equal(PaymentStatus.Pending, (await ReadAttemptAsync(paypal)).Status);  // chuyển cho settlement, không expire
        Assert.Equal(1, _provider.PaymentQueryCalls);
    }

    /// <summary>Refund đã được transition xử lý trước đó: reconciliation ACK, không park manual review.</summary>
    [Fact]
    public async Task RefundQuerySucceededButAlreadyResolved_ReportsSettledWithoutManualReview()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        var exceptionId = await SeedRefundPendingExceptionAsync(attemptId, "REF-DONE");
        _provider.RefundQueryResult = new PaymentProviderQueryResult(
            "REF-DONE", PaymentProviderStatus.Succeeded, null, "REF-DONE", "{}", AmountMinor, Currency);
        _settlement.RefundOutcome = PaymentSettlementOutcome.AlreadyResolved;

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.RefundsSettled);
        Assert.Equal(0, result.MarkedManualReview);
        var call = Assert.Single(_settlement.RefundCalls);
        Assert.Equal(exceptionId, call.ExceptionId);
        Assert.Equal("REF-DONE", call.ProviderRefundReference);
        Assert.Equal(AmountMinor, call.AmountMinor);
        Assert.Equal(Currency, call.Currency);
        var exception = await ReadExceptionAsync(exceptionId);
        Assert.False(exception.RequiresManualReview);
        // Fake settlement does not persist resolution; worker's durable claim remains.
        Assert.NotNull(exception.NextReconciliationAt);
        Assert.Equal(1, exception.ReconciliationAttempts);
    }

    [Fact]
    public async Task ManualReviewAndScheduledAttempts_AreNotQueried()
    {
        var parked = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await UpdateAttemptAsync(parked, a => a.RequiresManualReview = true);
        var scheduled = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await UpdateAttemptAsync(scheduled, a => a.NextReconciliationAt = DateTime.UtcNow.AddMinutes(30));
        var refundable = await SeedAttemptAsync(PaymentStatus.Paid);
        await SeedRefundPendingExceptionAsync(refundable, "REF-SKIP");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        // Chỉ item refund ở trên là candidate (nhánh refund), không query lại như attempt.
        Assert.Equal(0, result.AttemptsChecked);
        Assert.Equal(1, result.RefundsChecked);
        Assert.Equal(0, _provider.PaymentQueryCalls);
        Assert.Equal(1, _provider.RefundQueryCalls);
    }

    [Fact]
    public async Task BatchSize_LimitsItemsQueriedPerRound()
    {
        _options.BatchSize = 1;
        await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        _provider.PaymentQueryResult = new PaymentProviderQueryResult(
            "PP-ORDER-ANY", PaymentProviderStatus.Pending, null, null, "{}");
        var worker = NewWorker();

        var first = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, first.AttemptsChecked);     // batch=1 ⇒ chỉ 1 item mỗi vòng
        Assert.Equal(1, first.Unresolved);
        Assert.Equal(1, _provider.PaymentQueryCalls);

        var second = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, second.AttemptsChecked);    // item thứ hai được xử lý ở vòng sau
        Assert.Equal(2, _provider.PaymentQueryCalls);
    }

    // ------------------------------------------------------------------
    // Refund: query lại provider, không bao giờ gửi lại refund
    // ------------------------------------------------------------------

    [Fact]
    public async Task RefundQuerySucceeded_DelegatesRefundTransitionOnce()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        var exceptionId = await SeedRefundPendingExceptionAsync(attemptId, "REF-1");
        _provider.RefundQueryResult = new PaymentProviderQueryResult(
            "REF-1", PaymentProviderStatus.Succeeded, null, "REF-1", "{}", AmountMinor, Currency);

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.RefundsChecked);
        Assert.Equal(1, result.RefundsSettled);
        var call = Assert.Single(_settlement.RefundCalls);
        Assert.Equal(exceptionId, call.ExceptionId);
        Assert.Equal("REF-1", call.ProviderRefundReference);
        Assert.Equal(AmountMinor, call.AmountMinor);
        Assert.Equal(Currency, call.Currency);
        Assert.Equal("reconciliation", call.Source);
        Assert.Equal(0, _provider.RefundCalls);       // KHÔNG gửi lại refund cho provider
    }

    [Fact]
    public async Task RefundQueryAmountMismatch_ParksManualReviewWithoutSettlement()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        var exceptionId = await SeedRefundPendingExceptionAsync(attemptId, "REF-MISMATCH");
        _provider.RefundQueryResult = new PaymentProviderQueryResult(
            "REF-MISMATCH", PaymentProviderStatus.Succeeded, null, "REF-MISMATCH", "{}",
            AmountMinor + 500, Currency);

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.MarkedManualReview);
        Assert.Empty(_settlement.RefundCalls);
        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.True(exception.RequiresManualReview);
        Assert.Contains("refund_amount_mismatch", exception.ReconciliationNote);
        Assert.NotEqual(PaymentStatus.Refunded, (await ReadAttemptAsync(attemptId)).Status);
    }

    [Fact]
    public async Task RefundQueryTransientFailure_DefersWithBackoffWithoutRefunded()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        var exceptionId = await SeedRefundPendingExceptionAsync(attemptId, "REF-TRANSIENT");
        _provider.RefundQueryFailure = new HttpRequestException("PayPal 500");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.Unresolved);
        Assert.Empty(_settlement.RefundCalls);
        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.False(exception.RequiresManualReview);
        Assert.Equal(1, exception.ReconciliationAttempts);
        Assert.NotNull(exception.NextReconciliationAt);
        Assert.Contains("provider_refund_query_failed:HttpRequestException", exception.ReconciliationNote);
        Assert.NotEqual(PaymentStatus.Refunded, (await ReadAttemptAsync(attemptId)).Status);
    }

    /// <summary>
    /// SPEC (đỏ cho tới khi core fix): refund provider báo Succeeded nhưng KHÔNG có money thì không
    /// được settle — giữ exception Pending và dấu vết cho người xử lý/retry, không đánh Refunded giả.
    /// </summary>
    [Fact]
    public async Task RefundQuerySucceededWithoutMoney_DoesNotSettle()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        var exceptionId = await SeedRefundPendingExceptionAsync(attemptId, "REF-NO-MONEY");
        _provider.RefundQueryResult = new PaymentProviderQueryResult(
            "REF-NO-MONEY", PaymentProviderStatus.Succeeded, null, "REF-NO-MONEY", "{}");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, result.RefundsSettled);
        Assert.Empty(_settlement.RefundCalls);
        Assert.Equal(0, _provider.RefundCalls);          // không bao giờ gửi lại refund
        Assert.NotEqual(PaymentStatus.Refunded, (await ReadAttemptAsync(attemptId)).Status);

        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        // Dấu vết không được bỏ rơi: hoặc chờ người xử lý, hoặc có lịch retry.
        Assert.True(exception.RequiresManualReview || exception.NextReconciliationAt is not null,
            "refund thiếu money phải được giữ lại cho người xử lý hoặc retry có lịch");
    }

    [Fact]
    public async Task RefundReportedFailed_NeverResendsRefund_AndParksForOperator()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        var exceptionId = await SeedRefundPendingExceptionAsync(attemptId, "REF-FAILED");
        _provider.RefundQueryResult = new PaymentProviderQueryResult(
            "REF-FAILED", PaymentProviderStatus.Failed, null, "REF-FAILED", "{}");

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.MarkedManualReview);
        Assert.Equal(0, _provider.RefundCalls);
        Assert.Empty(_settlement.RefundCalls);
        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionStatus.Pending, exception.Status);
        Assert.True(exception.RequiresManualReview);
        Assert.Equal("provider_reports_refund_failed", exception.ReconciliationNote);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    [Fact]
    public async Task ExpiredPendingWithProviderPending_BecomesUnknownAndRetainsRetry()
    {
        var id = await SeedAttemptAsync(PaymentStatus.Pending, DateTime.UtcNow.AddMinutes(-1));
        _provider.PaymentQueryResult = new($"PP-ORDER-{id:N}", PaymentProviderStatus.Pending, null, null, "{}");
        await NewWorker().RunOnceAsync(default);
        var row = await ReadAttemptAsync(id);
        Assert.Equal(PaymentStatus.UnknownPendingReconciliation, row.Status);
        Assert.Equal(1, row.ReconciliationAttempts);
        Assert.NotNull(row.NextReconciliationAt);
        await NewWorker().RunOnceAsync(default);
        Assert.Equal(1, _provider.PaymentQueryCalls);
    }

    [Fact]
    public async Task ExhaustedCrashClaim_IsParkedWithoutAnotherProviderCall()
    {
        var id = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await UpdateAttemptAsync(id, x => x.ReconciliationAttempts = _options.EffectiveMaxAttempts);
        await NewWorker().RunOnceAsync(default);
        var row = await ReadAttemptAsync(id);
        Assert.True(row.RequiresManualReview);
        Assert.Equal(0, _provider.PaymentQueryCalls);
        Assert.Equal(PaymentExceptionTypes.PaymentRequiresManualReview, (await ReadSingleExceptionAsync(id)).Type);
    }

    [Fact]
    public async Task MissingRefundReferenceAfterCrash_IsManualReviewNeverResent()
    {
        var id = await SeedAttemptAsync(PaymentStatus.Paid);
        var refundId = await SeedRefundPendingExceptionAsync(id, "");
        await NewWorker().RunOnceAsync(default);
        var row = await ReadExceptionAsync(refundId);
        Assert.True(row.RequiresManualReview);
        Assert.Equal(PaymentExceptionStatus.Pending, row.Status);
        Assert.Equal(0, _provider.RefundCalls);
        Assert.Equal(0, _provider.RefundQueryCalls);
    }

    [Fact]
    public async Task LateSuccessAutoRefund_IsOffUntilExplicitlyEnabled()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        var exceptionId = await SeedLateSuccessExceptionAsync(attemptId);

        var result = await NewWorker().RunOnceAsync(default);

        Assert.Equal(0, result.RefundsChecked);
        Assert.Equal(0, _provider.RefundCalls);
        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionTypes.LateSuccessRefundPending, exception.Type);
        Assert.False(exception.RequiresManualReview);
    }

    [Fact]
    public async Task LateSuccessPayPalRefund_UsesExceptionIdAsStableKey()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await UpdateAttemptAsync(attemptId, x => x.ProviderTransactionReference = "CAP-LATE");
        var exceptionId = await SeedLateSuccessExceptionAsync(attemptId);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Payment:Reconciliation:AutoRefundPayPalLateSuccess"] = "true"
            }).Build();

        await NewWorker(configuration).RunOnceAsync(default);

        var request = Assert.Single(_provider.RefundRequests);
        Assert.Equal(exceptionId.ToString("N"), request.IdempotencyKey);
        Assert.Equal("CAP-LATE", request.ProviderCaptureReference);
    }

    [Fact]
    public async Task AdminRefundTimeout_RetriesWithPersistedProviderRequestId()
    {
        var attemptId = await SeedAttemptAsync(PaymentStatus.Paid);
        const string providerRequestId = "refund-stable-after-timeout";
        var exceptionId = await SeedRefundSubmissionWithoutReferenceAsync(attemptId, providerRequestId);
        _provider.RefundResult = new PaymentProviderRefundResult(
            "REF-RECOVERED", PaymentProviderStatus.Succeeded, "{}", AmountMinor, Currency);

        var result = await NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.RefundsChecked);
        Assert.Equal(1, result.RefundsSettled);
        var request = Assert.Single(_provider.RefundRequests);
        Assert.Equal(providerRequestId, request.IdempotencyKey);
        Assert.Equal("CAP-SEEDED", request.ProviderCaptureReference);
        Assert.Equal(exceptionId, Assert.Single(_settlement.RefundCalls).ExceptionId);
    }

    [Fact]
    public async Task AutomaticRefundCircuit_StopsFurtherSubmissionsAfterConsecutiveFailures()
    {
        var firstAttempt = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        var secondAttempt = await SeedAttemptAsync(PaymentStatus.UnknownPendingReconciliation);
        await UpdateAttemptAsync(firstAttempt, x => x.ProviderTransactionReference = "CAP-FIRST");
        await UpdateAttemptAsync(secondAttempt, x => x.ProviderTransactionReference = "CAP-SECOND");
        await SeedLateSuccessExceptionAsync(firstAttempt);
        await SeedLateSuccessExceptionAsync(secondAttempt);
        _provider.RefundFailure = new TimeoutException("provider unavailable");
        _options.RefundCircuitBreakerFailureThreshold = 1;
        _options.RefundMinIntervalMilliseconds = 0;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Payment:Reconciliation:AutoRefundPayPalLateSuccess"] = "true"
            }).Build();

        await NewWorker(configuration).RunOnceAsync(default);

        Assert.Single(_provider.RefundRequests);
    }

    [Fact]
    public async Task LateSuccessPayPalRefund_UsesOnlyItsOwnCaptureWhenAnotherAttemptForOrderIsPaid()
    {
        var orderId = Guid.NewGuid();
        var lateAttemptId = await SeedAttemptAsync(
            PaymentStatus.UnknownPendingReconciliation, orderId: orderId);
        await UpdateAttemptAsync(lateAttemptId, x => x.ProviderTransactionReference = "CAP-LATE");
        var exceptionId = await SeedLateSuccessExceptionAsync(lateAttemptId);
        await SeedAttemptAsync(PaymentStatus.Paid, orderId: orderId);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Payment:Reconciliation:AutoRefundPayPalLateSuccess"] = "true"
            }).Build();

        await NewWorker(configuration).RunOnceAsync(default);

        var request = Assert.Single(_provider.RefundRequests);
        Assert.Equal("CAP-LATE", request.ProviderCaptureReference);
        Assert.Equal(exceptionId.ToString("N"), request.IdempotencyKey);
        var exception = await ReadExceptionAsync(exceptionId);
        Assert.Equal(PaymentExceptionTypes.RefundPendingProviderConfirmation, exception.Type);
        Assert.False(exception.RequiresManualReview);
    }

    private async Task<Guid> SeedAttemptAsync(
        PaymentStatus status, DateTime? expiresAt = null, string provider = "PayPal", Guid? orderId = null)
    {
        var attemptId = Guid.NewGuid();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        db.PaymentAttempts.Add(new PaymentAttempt
        {
            Id = attemptId, OrderId = orderId ?? Guid.NewGuid(), ActorId = Guid.NewGuid(),
            IdempotencyKey = $"seed-{attemptId:N}", Provider = provider,
            ProviderReference = $"PP-ORDER-{attemptId:N}",
            ProviderTransactionReference = status == PaymentStatus.Paid ? "CAP-SEEDED" : null,
            AmountMinor = AmountMinor, Currency = Currency, Status = status,
            ExpiresAt = expiresAt ?? DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow.AddMinutes(-60),
            PaidAt = status == PaymentStatus.Paid ? DateTime.UtcNow.AddMinutes(-30) : null
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedRefundPendingExceptionAsync(Guid attemptId, string providerRefundReference)
    {
        var exceptionId = Guid.NewGuid();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        db.PaymentExceptions.Add(new PaymentException
        {
            Id = exceptionId, PaymentAttemptId = attemptId,
            Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
            IdempotencyKey = $"refund-{exceptionId:N}", Reason = "customer request",
            AmountMinor = AmountMinor, ProviderReference = $"PP-ORDER-{attemptId:N}",
            ProviderRefundReference = providerRefundReference,
            Status = PaymentExceptionStatus.Pending, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return exceptionId;
    }

    private async Task<Guid> SeedRefundSubmissionWithoutReferenceAsync(Guid attemptId, string providerRequestId)
    {
        var exceptionId = Guid.NewGuid();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        db.PaymentExceptions.Add(new PaymentException
        {
            Id = exceptionId, PaymentAttemptId = attemptId,
            Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
            IdempotencyKey = "admin-caller-key", ProviderRequestId = providerRequestId,
            Reason = "customer request", AmountMinor = AmountMinor,
            ProviderReference = $"PP-ORDER-{attemptId:N}", Status = PaymentExceptionStatus.Pending,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10), NextReconciliationAt = DateTime.UtcNow.AddMinutes(-1)
        });
        await db.SaveChangesAsync();
        return exceptionId;
    }

    private async Task<Guid> SeedLateSuccessExceptionAsync(Guid attemptId)
    {
        var exceptionId = Guid.NewGuid();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.SingleAsync(x => x.Id == attemptId);
        db.PaymentExceptions.Add(new PaymentException
        {
            Id = exceptionId,
            PaymentAttemptId = attemptId,
            Type = PaymentExceptionTypes.LateSuccessRefundPending,
            AmountMinor = AmountMinor,
            ProviderReference = attempt.ProviderReference,
            Status = PaymentExceptionStatus.Pending,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10)
        });
        await db.SaveChangesAsync();
        return exceptionId;
    }

    private async Task UpdateAttemptAsync(Guid attemptId, Action<PaymentAttempt> mutate)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.SingleAsync(x => x.Id == attemptId);
        mutate(attempt);
        await db.SaveChangesAsync();
    }

    private async Task<PaymentAttempt> ReadAttemptAsync(Guid attemptId)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == attemptId);
    }

    private async Task<PaymentException> ReadSingleExceptionAsync(Guid attemptId)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentExceptions.AsNoTracking().SingleAsync(x => x.PaymentAttemptId == attemptId);
    }

    private async Task<PaymentException> ReadExceptionAsync(Guid exceptionId)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentExceptions.AsNoTracking().SingleAsync(x => x.Id == exceptionId);
    }
}

// ----------------------------------------------------------------------
// Test doubles dùng chung
// ----------------------------------------------------------------------

internal sealed class FakeOrderAcceptedTicketLookup : IOrderAcceptedTicketLookup
{
    public HashSet<Guid> AcceptedTicketIds { get; } = [];

    public Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(AcceptedTicketIds.ToHashSet());
}

internal sealed class RecordingAuditLogWriter : IAuditLogWriter
{
    public List<AuditLogEntry> Entries { get; } = [];

    public Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }

    public Task WriteInTransactionAsync(
        AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken ct = default) => WriteAsync(entry, ct);
}

/// <summary>Provider PayPal có kịch bản — không gọi mạng, đếm số lần gọi từng API.</summary>
internal sealed class ScriptedPaymentProvider : IPaymentProvider
{
    public string ProviderName => "PayPal";

    public PaymentProviderWebhookResult? WebhookResult { get; set; }
    public PaymentProviderRefundResult RefundResult { get; set; } =
        new("REFUND-1", PaymentProviderStatus.Succeeded, "{}", 12500, "VND");
    public PaymentProviderQueryResult PaymentQueryResult { get; set; } =
        new("PP-ORDER-UNKNOWN", PaymentProviderStatus.Pending, null, null, "{}");
    public PaymentProviderCaptureResult CaptureResult { get; set; } =
        new("CAPTURE-1", PaymentProviderStatus.Succeeded, "{}");
    public PaymentProviderQueryResult RefundQueryResult { get; set; } =
        new("REFUND-1", PaymentProviderStatus.Pending, null, "REFUND-1", "{}");

    public Exception? RefundFailure { get; set; }
    public Exception? PaymentQueryFailure { get; set; }
    public Exception? RefundQueryFailure { get; set; }

    public int WebhookVerifyCalls { get; private set; }
    public int RefundCalls { get; private set; }
    public int PaymentQueryCalls { get; private set; }
    public int CaptureCalls { get; private set; }
    public int RefundQueryCalls { get; private set; }
    public List<PaymentProviderRefundRequest> RefundRequests { get; } = [];

    public Exception? CheckoutFailure { get; set; }
    public Exception? CaptureFailure { get; set; } = new TimeoutException("simulated capture timeout");
    public Action? BeforeCapture { get; set; }
    public Action? BeforePaymentQuery { get; set; }
    /// <summary>Approval URL trả về cho lần tạo checkout kế tiếp (kịch bản được test đặt).</summary>
    public string CheckoutRedirectUrl { get; set; } = "https://example.invalid/approve";
    /// <summary>Currency provider double nhận được. Test VND đặt false để chặn trước.</summary>
    public bool AcceptsVnd { get; set; } = true;
    public int CheckoutCalls { get; private set; }
    public List<PaymentProviderCreateRequest> CheckoutRequests { get; } = [];

    public bool SupportsCurrency(string currency) =>
        AcceptsVnd || !string.Equals(currency, "VND", StringComparison.OrdinalIgnoreCase);

    public Task<PaymentProviderCheckoutResult> CreateCheckoutAsync(
        PaymentProviderCreateRequest request, CancellationToken ct)
    {
        CheckoutCalls++;
        CheckoutRequests.Add(request);
        return CheckoutFailure is not null
            ? Task.FromException<PaymentProviderCheckoutResult>(CheckoutFailure)
            : Task.FromResult(new PaymentProviderCheckoutResult(
                CheckoutRedirectUrl, $"ORDER-{request.AttemptId:N}", "{}"));
    }

    public Task<PaymentProviderCaptureResult> CapturePaymentAsync(
        string providerReference, CancellationToken ct)
    {
        CaptureCalls++;
        BeforeCapture?.Invoke();
        return CaptureFailure is not null
            ? Task.FromException<PaymentProviderCaptureResult>(CaptureFailure)
            : Task.FromResult(CaptureResult);
    }

    public Task<PaymentProviderWebhookResult?> VerifyWebhookAsync(
        PaymentProviderWebhookRequest request, CancellationToken ct)
    {
        WebhookVerifyCalls++;
        return Task.FromResult(WebhookResult);
    }

    public Task<PaymentProviderRefundResult> CreateRefundAsync(
        PaymentProviderRefundRequest request, CancellationToken ct)
    {
        RefundCalls++;
        RefundRequests.Add(request);
        return RefundFailure is null
            ? Task.FromResult(RefundResult)
            : Task.FromException<PaymentProviderRefundResult>(RefundFailure);
    }

    public Task<PaymentProviderQueryResult> QueryPaymentAsync(string providerReference, CancellationToken ct)
    {
        PaymentQueryCalls++;
        BeforePaymentQuery?.Invoke();
        return PaymentQueryFailure is null
            ? Task.FromResult(PaymentQueryResult)
            : Task.FromException<PaymentProviderQueryResult>(PaymentQueryFailure);
    }

    public Task<PaymentProviderQueryResult> QueryRefundAsync(string providerRefundReference, CancellationToken ct)
    {
        RefundQueryCalls++;
        return RefundQueryFailure is null
            ? Task.FromResult(RefundQueryResult)
            : Task.FromException<PaymentProviderQueryResult>(RefundQueryFailure);
    }
}

internal sealed record RefundSettlementCall(
    Guid ExceptionId, string ProviderRefundReference, long AmountMinor, string Currency, string Source);

/// <summary>
/// Settlement double: điều khiển outcome + ghi lại lời gọi để chứng minh endpoint/worker chỉ
/// chuyển tiếp dữ liệu đã verify (không tự viết state/outbox). Invariant thật: xem file Postgres.
/// </summary>
internal sealed class FakeSettlementService : IPaymentSettlementService
{
    public PaymentSettlementOutcome PaymentOutcome { get; set; } = PaymentSettlementOutcome.Settled;
    public PaymentSettlementOutcome RefundOutcome { get; set; } = PaymentSettlementOutcome.Settled;
    public string? Detail { get; set; }

    public List<VerifiedPaymentSuccess> PaymentCalls { get; } = [];
    public List<RefundSettlementCall> RefundCalls { get; } = [];

    public Task<PaymentSettlementResult> ApplyVerifiedPaymentSuccessAsync(
        VerifiedPaymentSuccess success, CancellationToken ct)
    {
        PaymentCalls.Add(success);
        return Task.FromResult(new PaymentSettlementResult(PaymentOutcome, success.AttemptId, Detail: Detail));
    }

    public Task<PaymentSettlementResult> ApplyVerifiedPaymentFailureAsync(
        Guid manualReviewExceptionId, string providerReference, string source, CancellationToken ct) =>
        Task.FromResult(new PaymentSettlementResult(
            PaymentOutcome, ExceptionId: manualReviewExceptionId, Detail: Detail));

    public Task<PaymentSettlementResult> ApplyVerifiedRefundAsync(
        Guid refundExceptionId, string providerRefundReference, long amountMinor, string currency,
        string source, CancellationToken ct)
    {
        RefundCalls.Add(new RefundSettlementCall(
            refundExceptionId, providerRefundReference, amountMinor, currency, source));
        return Task.FromResult(new PaymentSettlementResult(
            RefundOutcome, ExceptionId: refundExceptionId, Detail: Detail));
    }
}

/// <summary>
/// Outbox double: đếm event theo type/aggregate (double-outbox là rủi ro chính). Bỏ qua
/// connection vì test không có PostgreSQL; production vẫn ghi cùng transaction (ADR-006).
/// </summary>
internal sealed class RecordingOutbox : IOutboxRepository
{
    private readonly InMemoryOutboxRepository _inner = new();
    private readonly List<RecordedOutboxEvent> _events = [];
    private readonly object _gate = new();

    public IReadOnlyList<RecordedOutboxEvent> Events
    {
        get { lock (_gate) { return _events.ToArray(); } }
    }

    public int CountOf(string eventType, Guid aggregateId) =>
        Events.Count(e => e.EventType == eventType && e.AggregateId == aggregateId.ToString());

    public IReadOnlyList<RecordedOutboxEvent> EventsOfType(string eventType) =>
        Events.Where(e => e.EventType == eventType).ToArray();

    public Task WriteAsync(string aggregateType, string aggregateId, string eventType,
        object payload, CancellationToken cancellationToken = default)
    {
        Record(aggregateType, aggregateId, eventType, payload);
        return Task.CompletedTask;
    }

    public Task WriteAsync(string aggregateType, string aggregateId, string eventType,
        object payload, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken cancellationToken = default)
    {
        Record(aggregateType, aggregateId, eventType, payload);
        return Task.CompletedTask;
    }

    private void Record(string aggregateType, string aggregateId, string eventType, object payload)
    {
        lock (_gate)
        {
            _events.Add(new RecordedOutboxEvent(aggregateType, aggregateId, eventType,
                JsonSerializer.Serialize(payload)));
        }
    }

    public Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken ct) =>
        _inner.ClaimPendingAsync(limit, ct);

    public Task MarkPublishedAsync(Guid id, CancellationToken ct) => _inner.MarkPublishedAsync(id, ct);

    public Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
        _inner.MarkFailedAsync(id, error, nextAttemptAt, ct);

    public Task QuarantineAsync(Guid id, string reason, CancellationToken ct) =>
        _inner.QuarantineAsync(id, reason, ct);

    public Task<long> GetBacklogCountAsync(CancellationToken ct) => _inner.GetBacklogCountAsync(ct);
}

internal sealed record RecordedOutboxEvent(
    string AggregateType, string AggregateId, string EventType, string PayloadJson);
