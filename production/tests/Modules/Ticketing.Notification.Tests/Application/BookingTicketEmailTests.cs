using System.Security.Cryptography;
using System.Text.Json;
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

    private static OutboxMessage TicketIssuedMessage(Guid orderId) => new(
        Guid.NewGuid(), "order", orderId.ToString("D"), "ticket.issued",
        JsonSerializer.Serialize(new { orderId }), DateTimeOffset.UtcNow, null, 0,
        DateTimeOffset.UtcNow, null, null);

    private sealed class FakeBookingOrderReader(BookingOrderNotificationDto order) : IBookingOrderReader
    {
        public Task<BookingOrderNotificationDto?> GetForNotificationAsync(Guid orderId, CancellationToken cancellationToken = default)
            => Task.FromResult<BookingOrderNotificationDto?>(orderId == order.OrderId ? order : null);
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
