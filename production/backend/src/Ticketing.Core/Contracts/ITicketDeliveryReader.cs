namespace Ticketing.Core.Contracts;

/// <summary>Ticketing → Notification delivery data. QR tokens exist only in this in-process result.</summary>
public sealed record TicketDeliveryQrDto(
    Guid TicketId,
    int Ordinal,
    string TicketTypeName,
    string? SeatLabel,
    Guid? SectionId,
    string Token);

public interface ITicketDeliveryReader
{
    Task<IReadOnlyList<TicketDeliveryQrDto>> GetIssuedOrderTicketsAsync(
        Guid orderId,
        CancellationToken cancellationToken = default);
}
