using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Issues the same short-lived QR token as the buyer QR query, for the email consumer.</summary>
public sealed class TicketDeliveryReader(
    TicketingDbContext db,
    IBookingOrderReader orders,
    ICatalogShowScheduleReader schedule,
    ITicketQrSigner signer,
    QrKeyRing keyRing,
    IOptions<QrSigningOptions> options) : ITicketDeliveryReader
{
    public async Task<IReadOnlyList<TicketDeliveryQrDto>> GetIssuedOrderTicketsAsync(
        Guid orderId, CancellationToken cancellationToken = default)
    {
        var order = await orders.GetForNotificationAsync(orderId, cancellationToken)
            ?? throw new InvalidOperationException("Ticket delivery references an unreadable order.");
        var orderItemIds = order.Lines.Select(line => line.OrderItemId).ToArray();
        if (!keyRing.IsConfigured)
            throw new InvalidOperationException("Ticket QR signing is not configured.");

        var tickets = await db.Tickets.AsNoTracking()
            .Where(ticket => orderItemIds.Contains(ticket.OrderItemId)
                             && ticket.ActorId == order.BuyerUserId
                             && ticket.Status == TicketStatus.Issued)
            .OrderBy(ticket => ticket.OrderItemId)
            .ThenBy(ticket => ticket.Ordinal)
            .Select(ticket => new
            {
                ticket.Id, ticket.ShowId, ticket.TokenVersion, ticket.Ordinal,
                ticket.OrderItemId, ticket.SeatLabel, ticket.SectionId
            })
            .ToListAsync(cancellationToken);

        var expectedCount = order.Lines.Sum(line => line.Quantity);
        if (tickets.Count != expectedCount)
            throw new InvalidOperationException("Ticket issuance is incomplete for this order.");

        var show = await schedule.GetScheduleAsync(order.ShowId, cancellationToken)
            ?? throw new InvalidOperationException("Ticket show schedule is unavailable.");
        if (show.IsCancelled)
            throw new InvalidOperationException("Ticket show is cancelled.");

        var expiry = new DateTimeOffset(DateTime.SpecifyKind(show.EndAt, DateTimeKind.Utc))
            .Add(options.Value.ExpiryBuffer);
        var nameByItem = order.Lines.ToDictionary(line => line.OrderItemId, line => line.TicketTypeName);

        return tickets.Select(ticket => new TicketDeliveryQrDto(
            ticket.Id,
            ticket.Ordinal,
            nameByItem.GetValueOrDefault(ticket.OrderItemId, string.Empty),
            ticket.SeatLabel,
            ticket.SectionId,
            signer.Sign(ticket.Id, ticket.ShowId, ticket.TokenVersion, expiry).Token)).ToList();
    }
}
