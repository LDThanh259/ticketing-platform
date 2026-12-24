using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Exceptions;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Tests.Fakes;
using Ticketing.Ticketing.Application.Qr;
using Xunit;

namespace Ticketing.Notification.Tests.Application;

public sealed class BookingTicketEmailTests
{
    [Fact]
    public async Task EmailWaitsForEveryIssuedTicket_ThenSendsOneVerifiedQrPerTicket()
    {
        await using var db = TestDb.Create(nameof(EmailWaitsForEveryIssuedTicket_ThenSendsOneVerifiedQrPerTicket));
        var signer = CreateSigner();
        var userId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        db.NotificationUsers.Add(new NotificationUser(userId, "buyer@example.com", null, "buyer"));
        var preference = UserNotificationPreference.Create(userId, NotificationType.Order);
        preference.UpdatePreference(enableEmail: false);
        db.UserNotificationPreferences.Add(preference);
        await db.SaveChangesAsync();

        var template = BookingTemplate("Event default: {{EventName}}", isEmailEnabled: false);
        var email = new FakeEmailService();
        var service = NotificationServiceHarness.Create(db, template, email).Service;
        var tickets = new FakeTicketDeliveryReader();
        var order = new BookingOrderNotificationDto(
            orderId, userId, 500_000, "VND", Guid.NewGuid(),
            [
                new(Guid.NewGuid(), Guid.NewGuid(), "Vé <VIP>", 1),
                new(Guid.NewGuid(), Guid.NewGuid(), "Vé thường", 1)
            ]);
        var consumer = new BookingSucceededNotificationConsumer(
            service,
            new FakeBookingOrderReader(order),
            new FakeCatalogEventReader(new CatalogEventContextDto(Guid.NewGuid(), "<script>&Event</script>", Guid.NewGuid())),
            new FakeShowScheduleReader(new ShowScheduleDto(DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3), false)),
            tickets,
            NullLogger<BookingSucceededNotificationConsumer>.Instance);

        Assert.Equal("ticket.issued", consumer.EventType);
        var message = TicketIssuedMessage(orderId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => consumer.HandleAsync(message, CancellationToken.None));
        Assert.Equal(0, email.SendCount);

        var showId = order.ShowId;
        tickets.Items =
        [
            signer.Sign(Guid.NewGuid(), showId, 1, DateTimeOffset.UtcNow.AddDays(3), "Vé <VIP>", "A-12"),
            signer.Sign(Guid.NewGuid(), showId, 1, DateTimeOffset.UtcNow.AddDays(3), "Vé thường", null)
        ];
        foreach (var ticket in tickets.Items)
        {
            var verified = TicketQrVerifier.Verify(
                ticket.Token, signer.KeyRing.VerificationKeys(),
                signer.Options.Issuer, signer.Options.Audience, DateTimeOffset.UtcNow);
            Assert.Equal(TicketQrVerificationOutcome.Valid, verified.Outcome);
            Assert.Equal(ticket.TicketId.ToString("D"), verified.Payload!.TicketId);
        }

        await consumer.HandleAsync(message, CancellationToken.None);

        Assert.Equal(1, email.SendCount);
        var sent = Assert.Single(email.Sent);
        Assert.Equal(2, sent.Attachments!.Count);
        Assert.DoesNotContain("data:image/png;base64,", sent.Body);
        Assert.Contains("ticket-", sent.Body);
        Assert.All(sent.Attachments, image => Assert.Contains(image.FileName, sent.Body));
        Assert.Contains("&lt;script&gt;&amp;Event&lt;/script&gt;", sent.Body);
        Assert.Contains("&lt;VIP&gt;", sent.Body);
        Assert.Contains(orderId.ToString("N").ToUpperInvariant(), sent.Body);
        Assert.All(sent.Attachments, image => Assert.StartsWith("\x89PNG", System.Text.Encoding.Latin1.GetString(image.Content)));

        var saved = await db.Notifications.SingleAsync();
        var storedData = JsonSerializer.Serialize(saved.Data);
        Assert.DoesNotContain(tickets.Items[0].Token, storedData);
        Assert.DoesNotContain(tickets.Items[1].Token, storedData);
        Assert.DoesNotContain(Convert.ToBase64String(sent.Attachments[0].Content), storedData);
        Assert.DoesNotContain("data:image/png;base64,", saved.Content.EmailBody);
        Assert.DoesNotContain(Convert.ToBase64String(sent.Attachments[0].Content), saved.Content.EmailBody);
        var storedLogs = string.Join("|", saved.Logs.Select(log =>
            $"{log.ErrorMessage}|{log.RequestPayload}|{log.ResponsePayload}"));
        Assert.DoesNotContain(tickets.Items[0].Token, storedLogs);
        Assert.DoesNotContain(Convert.ToBase64String(sent.Attachments[0].Content), storedLogs);
    }

    [Fact]
    public async Task EssentialEmail_RetriesFailureOnce_AndDoesNotResendAfterSuccess()
    {
        await using var db = TestDb.Create(nameof(EssentialEmail_RetriesFailureOnce_AndDoesNotResendAfterSuccess));
        var userId = Guid.NewGuid();
        db.NotificationUsers.Add(new NotificationUser(userId, "buyer@example.com", null, "buyer"));
        await db.SaveChangesAsync();
        var email = new FakeEmailService { FailuresBeforeSuccess = 1 };
        var harness = NotificationServiceHarness.Create(db, BookingTemplate("{{EventName}}", false), email);
        var data = new Dictionary<string, object>
        {
            ["EventName"] = "Concert",
            ["OrderCode"] = "ORDER-1",
            ["TicketListHtml"] = "<p>Mã QR đính kèm: ticket-1.png</p>"
        };
        var images = new[] { new EmailAttachment { FileName = "ticket-1.png", ContentType = "image/png", Content = [1, 2, 3] } };

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            harness.Service.SendEssentialEmailAsync(
                userId, NotificationTemplateConstants.BookingSucceeded, data, Guid.NewGuid(), "ticket-email:1", images));
        await harness.Service.SendEssentialEmailAsync(
            userId, NotificationTemplateConstants.BookingSucceeded, data, Guid.NewGuid(), "ticket-email:1", images);
        await harness.Service.SendEssentialEmailAsync(
            userId, NotificationTemplateConstants.BookingSucceeded, data, Guid.NewGuid(), "ticket-email:1", images);

        Assert.Equal(2, email.SendCount);
        Assert.Single(await db.Notifications.ToListAsync());
        Assert.Single(await db.NotificationLogs.Where(log => log.Status == NotificationLogStatus.Success).ToListAsync());
    }

    [Fact]
    public async Task RefundRequestAndConfirmation_SendBuyerEmailsFromOutbox()
    {
        await using var db = TestDb.Create(nameof(RefundRequestAndConfirmation_SendBuyerEmailsFromOutbox));
        var userId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var exceptionId = Guid.NewGuid();
        db.NotificationUsers.Add(new NotificationUser(userId, "buyer@example.com", null, "buyer"));
        await db.SaveChangesAsync();

        var orders = new FakeBookingOrderReader(new BookingOrderNotificationDto(
            orderId, userId, 12500, "USD", showId, [new(Guid.NewGuid(), Guid.NewGuid(), "Standard", 1)],
            BuyerEmail: "buyer@example.com"));
        var events = new FakeCatalogEventReader(new CatalogEventContextDto(eventId, "Concert", null));
        var schedule = new FakeShowScheduleReader(new ShowScheduleDto(
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(2), false));

        var requestEmail = new FakeEmailService();
        var requested = new PaymentRefundNotificationConsumer(
            "payment.refund_requested",
            NotificationServiceHarness.Create(db,
                RefundTemplate(NotificationTemplateConstants.RefundRequested, "Request {{Reason}}"), requestEmail).Service,
            orders, events, schedule,
            NullLogger<PaymentRefundNotificationConsumer>.Instance);
        await requested.HandleAsync(RefundMessage("payment.refund_requested", orderId,
            new { exceptionId, orderId, reason = "customer request" }), CancellationToken.None);
        await requested.HandleAsync(RefundMessage("payment.refund_requested", orderId,
            new { exceptionId, orderId, reason = "customer request" }), CancellationToken.None);

        var completedEmail = new FakeEmailService();
        var completed = new PaymentRefundNotificationConsumer(
            "payment.refunded",
            NotificationServiceHarness.Create(db,
                RefundTemplate(NotificationTemplateConstants.RefundCompleted, "Refund confirmed {{EventName}}"), completedEmail).Service,
            orders, events, schedule,
            NullLogger<PaymentRefundNotificationConsumer>.Instance);
        await completed.HandleAsync(RefundMessage("payment.refunded", orderId,
            new { exceptionId, orderId, amountMinor = 12500, currency = "USD" }), CancellationToken.None);

        Assert.Single(requestEmail.Sent);
        Assert.Single(completedEmail.Sent);
        Assert.Equal("buyer@example.com", requestEmail.Sent[0].To);
        Assert.Equal("buyer@example.com", completedEmail.Sent[0].To);
        var notifications = await db.Notifications.OrderBy(notification => notification.Id).ToListAsync();
        Assert.Equal("customer request", notifications.Single(notification => notification.Data.ContainsKey("Reason")).Data["Reason"]);
        Assert.Equal("Concert", notifications.Single(notification => !notification.Data.ContainsKey("Reason")).Data["EventName"]);
        Assert.Equal(2, notifications.Count); // same exception + stage is deduplicated; completed is a separate stage
    }

    [Fact]
    public async Task RefundNoticeWithoutBuyerEmail_IsPermanentlyRejected()
    {
        await using var db = TestDb.Create(nameof(RefundNoticeWithoutBuyerEmail_IsPermanentlyRejected));
        var orderId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var orders = new FakeBookingOrderReader(new BookingOrderNotificationDto(
            orderId, userId, 12500, "USD", Guid.NewGuid(), [new(Guid.NewGuid(), Guid.NewGuid(), "Standard", 1)]));
        var events = new FakeCatalogEventReader(new CatalogEventContextDto(Guid.NewGuid(), "Concert", null));
        var schedule = new FakeShowScheduleReader(new ShowScheduleDto(
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(2), false));
        var email = new FakeEmailService();
        var consumer = new PaymentRefundNotificationConsumer(
            "payment.refund_requested",
            NotificationServiceHarness.Create(db,
                RefundTemplate(NotificationTemplateConstants.RefundRequested, "Request {{Reason}}"), email).Service,
            orders, events, schedule,
            NullLogger<PaymentRefundNotificationConsumer>.Instance);

        var error = await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(
            RefundMessage("payment.refund_requested", orderId,
                new { exceptionId = Guid.NewGuid(), orderId, reason = "customer request" }),
            CancellationToken.None));

        Assert.Contains("no buyer email recipient", error.Message);
        Assert.Equal(0, email.SendCount);
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [Fact]
    public void RefundRequestFallback_DoesNotPromiseARefundTimeframe()
    {
        var content = NotificationFallbackDefaults.Render(
            NotificationTemplateConstants.RefundRequested,
            new Dictionary<string, object>
            {
                ["TotalAmount"] = "125",
                ["Currency"] = "USD",
                ["BookingCode"] = "ABC12345",
                ["EventName"] = "Concert",
                ["Reason"] = "customer request"
            });

        Assert.Contains("ghi nhận yêu cầu", content.EmailBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"\b\d+\s*(?:ngày|days?)\b", RegexOptions.IgnoreCase), content.EmailBody);
    }

    [Fact]
    public async Task ResolverUsesEventTemplateThenAdminEventDefault()
    {
        await using var db = TestDb.Create(nameof(ResolverUsesEventTemplateThenAdminEventDefault));
        var userId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        db.NotificationUsers.Add(new NotificationUser(userId, "buyer@example.com", null, "buyer"));
        var adminTemplate = BookingTemplate("ADMIN {{EventName}}", true, NotificationTemplateScope.EventDefault, null);
        var eventTemplate = BookingTemplate("ORGANIZER {{EventName}}", false, NotificationTemplateScope.EventSpecific, eventId);
        db.NotificationTemplates.AddRange(adminTemplate, eventTemplate);
        await db.SaveChangesAsync();

        var email = new FakeEmailService();
        var service = NotificationServiceHarness.Create(
            db, email: email, templateResolver: new NotificationTemplateResolver(db)).Service;
        var data = new Dictionary<string, object>
        {
            ["EventName"] = "Event",
            ["OrderCode"] = "ORDER-2",
            ["TicketListHtml"] = "<p>Mã QR đính kèm: ticket-2.png</p>"
        };
        var image = new[] { new EmailAttachment { FileName = "ticket-2.png", ContentType = "image/png", Content = [1] } };

        await service.SendEssentialEmailAsync(userId, NotificationTemplateConstants.BookingSucceeded,
            data, eventId, "ticket-email:event", image);
        await service.SendEssentialEmailAsync(userId, NotificationTemplateConstants.BookingSucceeded,
            data, Guid.NewGuid(), "ticket-email:admin", image);

        Assert.Equal("ORGANIZER Event", email.Sent[0].Subject);
        Assert.Equal("ADMIN Event", email.Sent[1].Subject);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task EventCancellation_SendsBuyerNotice_OnlyWhenOrganizerAskedToNotify(bool notifyBuyers, int expectedEmails)
    {
        await using var db = TestDb.Create($"{nameof(EventCancellation_SendsBuyerNotice_OnlyWhenOrganizerAskedToNotify)}-{notifyBuyers}");
        var userId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        db.NotificationUsers.Add(new NotificationUser(userId, "buyer@example.com", null, "buyer"));
        await db.SaveChangesAsync();

        var order = new BookingOrderNotificationDto(
            orderId, userId, 12500, "USD", showId, [new(Guid.NewGuid(), Guid.NewGuid(), "Standard", 1)],
            BuyerEmail: "buyer@example.com");
        var template = NotificationTemplate.Create(NotificationTemplateConstants.BookingCancelled, "Cancelled");
        template.AddVersion("", "", "", "Cancelled", "Cancelled: {{Reason}}", "", "", ["Reason", "EventName"], "vi");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        var email = new FakeEmailService();
        var consumer = new EventCancellationNotificationConsumer(
            "catalog.event.cancelled",
            NotificationServiceHarness.Create(db, template, email).Service,
            new ListingOrderReader(order),
            new ListingEventReader(new CatalogEventContextDto(eventId, "Concert", null), showId),
            new FakeShowScheduleReader(new ShowScheduleDto(DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(2), false)),
            NullLogger<EventCancellationNotificationConsumer>.Instance);

        var payload = new global::Ticketing.Core.Contracts.IntegrationEvents.EventCancelledIntegrationEvent(
            eventId, "Nghệ sĩ ốm", DateTimeOffset.UtcNow, notifyBuyers);
        await consumer.HandleAsync(new OutboxMessage(
            Guid.NewGuid(), "event", eventId.ToString("D"), "catalog.event.cancelled",
            JsonSerializer.Serialize(payload), DateTimeOffset.UtcNow, null, 0, DateTimeOffset.UtcNow, null, null),
            CancellationToken.None);

        Assert.Equal(expectedEmails, email.Sent.Count);
        if (expectedEmails > 0) Assert.Equal("buyer@example.com", email.Sent[0].To);
    }

    private sealed class ListingOrderReader(BookingOrderNotificationDto order) : IBookingOrderReader
    {
        public Task<BookingOrderNotificationDto?> GetForNotificationAsync(Guid orderId, CancellationToken cancellationToken = default)
            => Task.FromResult<BookingOrderNotificationDto?>(orderId == order.OrderId ? order : null);

        public Task<IReadOnlyList<Guid>> ListNotifiableOrderIdsAsync(
            IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>(showIds.Contains(order.ShowId) ? [order.OrderId] : []);
    }

    private sealed class ListingEventReader(CatalogEventContextDto value, Guid showId) : ICatalogEventReader
    {
        public Task<CatalogEventContextDto?> GetByEventAsync(Guid eventId, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogEventContextDto?>(value.EventId == eventId ? value : null);
        public Task<CatalogEventContextDto?> GetByShowAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogEventContextDto?>(value);
        public Task<IReadOnlyList<Guid>> GetShowIdsByEventAsync(Guid eventId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>(eventId == value.EventId ? [showId] : []);
        public Task<IReadOnlyList<CatalogEventContextDto>> ListByOrganizationAsync(Guid organizationId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CatalogEventContextDto>>([value]);
    }

    private static NotificationTemplate BookingTemplate(
        string subject,
        bool isEmailEnabled,
        NotificationTemplateScope scope = NotificationTemplateScope.EventDefault,
        Guid? eventId = null)
    {
        var template = NotificationTemplate.Create(
            NotificationTemplateConstants.BookingSucceeded, "Booking succeeded", scope, eventId);
        template.AddVersion("", "", "", subject,
            "<main>{{EventName}}</main>{{TicketListHtml}}", "", "",
            ["EventName", "TicketListHtml"], "vi");
        template.UpdateChannelConfig(push: false, email: isEmailEnabled, sms: false);
        return template;
    }

    private static NotificationTemplate RefundTemplate(string code, string body)
    {
        var template = NotificationTemplate.Create(code, "Refund update");
        template.AddVersion("", "", "", "Refund update", body, "", "", ["Reason", "EventName"], "vi");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        return template;
    }

    private static OutboxMessage TicketIssuedMessage(Guid orderId) => new(
        Guid.NewGuid(), "order", orderId.ToString("D"), "ticket.issued",
        JsonSerializer.Serialize(new { orderId }), DateTimeOffset.UtcNow, null, 0,
        DateTimeOffset.UtcNow, null, null);

    private static OutboxMessage RefundMessage(string eventType, Guid orderId, object payload) => new(
        Guid.NewGuid(), "payment", orderId.ToString("D"), eventType,
        JsonSerializer.Serialize(payload), DateTimeOffset.UtcNow, null, 0,
        DateTimeOffset.UtcNow, null, null);

    private sealed class FakeBookingOrderReader(BookingOrderNotificationDto order) : IBookingOrderReader
    {
        public Task<BookingOrderNotificationDto?> GetForNotificationAsync(Guid orderId, CancellationToken cancellationToken = default)
            => Task.FromResult<BookingOrderNotificationDto?>(orderId == order.OrderId ? order : null);

        public Task<IReadOnlyList<Guid>> ListNotifiableOrderIdsAsync(
            IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private sealed class FakeCatalogEventReader(CatalogEventContextDto value) : ICatalogEventReader
    {
        public Task<CatalogEventContextDto?> GetByEventAsync(Guid eventId, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogEventContextDto?>(value.EventId == eventId ? value : null);
        public Task<CatalogEventContextDto?> GetByShowAsync(Guid showId, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogEventContextDto?>(value);
        public Task<IReadOnlyList<Guid>> GetShowIdsByEventAsync(Guid eventId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>([]);
        public Task<IReadOnlyList<CatalogEventContextDto>> ListByOrganizationAsync(Guid organizationId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CatalogEventContextDto>>([value]);
    }

    private sealed class FakeShowScheduleReader(ShowScheduleDto value) : ICatalogShowScheduleReader
    {
        public Task<ShowScheduleDto?> GetScheduleAsync(Guid showId, CancellationToken cancellationToken = default)
            => Task.FromResult<ShowScheduleDto?>(value);
    }

    private sealed class FakeTicketDeliveryReader : ITicketDeliveryReader
    {
        public IReadOnlyList<TicketDeliveryQrDto> Items { get; set; } = [];
        public Task<IReadOnlyList<TicketDeliveryQrDto>> GetIssuedOrderTicketsAsync(Guid orderId, CancellationToken cancellationToken = default)
            => Task.FromResult(Items);
    }

    private sealed class TestSignerContext(
        TicketQrSigner signer, QrKeyRing keyRing, QrSigningOptions options)
    {
        public TicketQrSigner Signer { get; } = signer;
        public QrKeyRing KeyRing { get; } = keyRing;
        public QrSigningOptions Options { get; } = options;

        public TicketDeliveryQrDto Sign(Guid id, Guid showId, int version, DateTimeOffset expiry, string name, string? seat)
            => new(id, version, name, seat, null, Signer.Sign(id, showId, version, expiry).Token);
    }

    private static TestSignerContext CreateSigner()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var options = new QrSigningOptions
        {
            Issuer = "https://api.example.test",
            Audience = "admission-test",
            Keys = [new QrKeyOptions { Kid = "test-key", PrivateKeyPem = key.ExportPkcs8PrivateKeyPem() }]
        };
        var wrapped = Options.Create(options);
        var ring = new QrKeyRing(wrapped);
        return new TestSignerContext(new TicketQrSigner(ring, wrapped), ring, options);
    }
}
