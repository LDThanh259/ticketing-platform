namespace Ticketing.Core.Contracts;

/// <summary>Checks whether an order has tickets accepted at the gate.</summary>
public interface IOrderAcceptedTicketLookup
{
    Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default);
}
