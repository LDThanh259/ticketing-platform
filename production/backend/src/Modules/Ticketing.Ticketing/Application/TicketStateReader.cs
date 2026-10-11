using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>
/// Implementation của <see cref="ITicketStateReader"/> (Prompt 6) — ảnh chụp trạng thái vé.
///
/// <para>Chỉ đọc bảng của Ticketing, không JOIN sang module khác; Admission không cần và không
/// được thấy DbContext này.</para>
/// </summary>
public sealed class TicketStateReader(TicketingDbContext db) : ITicketStateReader, ITicketOfflineSnapshotReader
{
    public async Task<TicketStateSnapshot?> GetSnapshotAsync(
        Guid ticketId, CancellationToken cancellationToken = default)
    {
        var row = await db.Tickets.AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.ShowId, t.Status, t.TokenVersion, t.SeatLabel, t.SectionId, t.RevokedAt,
                t.EventName, t.ShowStartAt, t.VenueName })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null ? null : ToSnapshot(row.Id, row.ShowId, row.Status, row.TokenVersion,
            row.SeatLabel, row.SectionId, row.EventName, row.ShowStartAt, row.VenueName, row.RevokedAt);
    }

    public async Task<IReadOnlyList<OfflineTicketSnapshot>> GetIssuedForShowAsync(
        Guid showId, CancellationToken cancellationToken = default) =>
        await db.Tickets.AsNoTracking()
            .Where(t => t.ShowId == showId && t.Status == TicketStatus.Issued)
            .OrderBy(t => t.Id)
            .Select(t => new OfflineTicketSnapshot(t.Id, t.ShowId, t.TokenVersion, t.SeatLabel, t.SectionId))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OfflineTicketChange>> GetChangesAsync(
        IReadOnlyCollection<OfflineTicketSnapshot> tickets, CancellationToken cancellationToken = default)
    {
        if (tickets.Count == 0) return [];

        var versions = tickets.ToDictionary(x => x.TicketId, x => x.TokenVersion);
        var ids = versions.Keys.ToArray();
        var rows = await db.Tickets.AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.TokenVersion, t.Status })
            .ToListAsync(cancellationToken);
        return rows
            .Where(t => !versions.TryGetValue(t.Id, out var version) || version != t.TokenVersion || t.Status == TicketStatus.Revoked)
            .Select(t => new OfflineTicketChange(t.Id, t.TokenVersion, t.Status == TicketStatus.Revoked))
            .ToList();
    }

    internal static TicketStateSnapshot ToSnapshot(
        Guid ticketId, Guid showId, TicketStatus status, int tokenVersion, string? seatLabel, Guid? sectionId,
        string? eventName = null, DateTime? showStartAt = null, string? venueName = null, DateTime? revokedAt = null) =>
        new(ticketId, showId,
            status == TicketStatus.Revoked ? TicketState.Revoked : TicketState.Issued,
            tokenVersion, seatLabel, sectionId, eventName, showStartAt, venueName, revokedAt);
}
