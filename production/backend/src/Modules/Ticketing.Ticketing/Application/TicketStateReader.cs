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
public sealed class TicketStateReader(TicketingDbContext db) : ITicketStateReader
{
    public async Task<TicketStateSnapshot?> GetSnapshotAsync(
        Guid ticketId, CancellationToken cancellationToken = default)
    {
        var row = await db.Tickets.AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.ShowId, t.Status, t.TokenVersion, t.SeatLabel, t.SectionId })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null ? null : ToSnapshot(row.Id, row.ShowId, row.Status, row.TokenVersion,
            row.SeatLabel, row.SectionId);
    }

    internal static TicketStateSnapshot ToSnapshot(
        Guid ticketId, Guid showId, TicketStatus status, int tokenVersion, string? seatLabel, Guid? sectionId) =>
        new(ticketId, showId,
            status == TicketStatus.Revoked ? TicketState.Revoked : TicketState.Issued,
            tokenVersion, seatLabel, sectionId);
}
