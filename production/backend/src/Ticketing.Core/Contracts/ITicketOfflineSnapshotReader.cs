namespace Ticketing.Core.Contracts;

/// <summary>Ticketing-owned read model for preparing a staff-scoped offline check-in bundle.</summary>
public interface ITicketOfflineSnapshotReader
{
    Task<IReadOnlyList<OfflineTicketSnapshot>> GetIssuedForShowAsync(
        Guid showId, CancellationToken cancellationToken = default);

    /// <summary>Return only tickets whose status or token version changed after bundle creation.</summary>
    Task<IReadOnlyList<OfflineTicketChange>> GetChangesAsync(
        IReadOnlyCollection<OfflineTicketSnapshot> tickets, CancellationToken cancellationToken = default);
}

public sealed record OfflineTicketSnapshot(
    Guid TicketId,
    Guid ShowId,
    int TokenVersion,
    string? SeatLabel,
    Guid? SectionId);

public sealed record OfflineTicketChange(Guid TicketId, int TokenVersion, bool IsRevoked);
