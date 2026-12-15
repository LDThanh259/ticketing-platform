using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;

namespace Ticketing.Catalog.Application.Queries;

public sealed record ImportBatch(string DatasetId, DateTime LastImportedAt, int Count);
public sealed record ImportTotals(int Total, int Partial, int Unverified, int Published);
public sealed record ImportEventRow(string SourceId, string DatasetId, Guid EventId, string Title,
    string? OrganizerName, DateTime ImportedAt, DateTime UpdatedAt, string SourceStatus,
    EventStatus EventStatus, int Shows, int TicketTypes);
public sealed record ImportDashboard(List<ImportBatch> Batches, ImportTotals Totals, int Page,
    int PageSize, List<ImportEventRow> Items, List<ImportInventoryRow>? Inventory, DateTime CheckedAt);

public sealed class ImportDashboardQuery(CatalogDbContext db, ImportInventoryQuery inventory)
{
    public async Task<ImportDashboard> ReadAsync(string? datasetId, string? search, string? status,
        int page, CancellationToken ct)
    {
        const int size = 10;
        var sources = db.EventSources.AsNoTracking().Where(x => x.Provider == "ticketbox.vn");
        var batches = await sources.GroupBy(x => x.DatasetId)
            .Select(g => new { DatasetId = g.Key, Last = g.Max(s => s.ImportedAt), Count = g.Count() })
            .OrderByDescending(g => g.Last).ThenBy(g => g.DatasetId)
            .Select(g => new ImportBatch(g.DatasetId, g.Last, g.Count)).ToListAsync(ct);

        if (!string.IsNullOrEmpty(datasetId))
            sources = sources.Where(x => x.DatasetId == datasetId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            sources = sources.Where(x => x.SourceId.Contains(term) || x.Event.Title.ToLower().Contains(term)
                || (x.Event.OrganizerName != null && x.Event.OrganizerName.ToLower().Contains(term)));
        }
        if (status == "published")
            sources = sources.Where(x => x.Event.Status == EventStatus.Published);
        else if (status == "pending")
            sources = sources.Where(x => x.Event.Status == EventStatus.PendingReview);
        else if (!string.IsNullOrEmpty(status))
            sources = sources.Where(x => x.Status == status);

        var totals = await sources.GroupBy(x => 1).Select(g => new ImportTotals(g.Count(),
            g.Count(x => x.Status == "partial"), g.Count(x => x.Status == "unverified"),
            g.Count(x => x.Event.Status == EventStatus.Published))).SingleOrDefaultAsync(ct)
            ?? new ImportTotals(0, 0, 0, 0);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(totals.Total / (double)size)));
        // Project only display fields. Never materialize the crawl or resolved JSON here.
        var items = await sources.OrderByDescending(x => x.ImportedAt).ThenBy(x => x.SourceId)
            .Skip((page - 1) * size).Take(size)
            .Select(x => new ImportEventRow(x.SourceId, x.DatasetId, x.EventId, x.Event.Title,
                x.Event.OrganizerName, x.ImportedAt, x.UpdatedAt, x.Status, x.Event.Status,
                x.Event.Shows.Count, x.Event.Shows.SelectMany(s => s.TicketTypes).Count()))
            .ToListAsync(ct);
        var ids = items.Where(x => x.EventStatus == EventStatus.Published).Select(x => x.EventId).ToArray();
        List<ImportInventoryRow>? rows = null;
        if (inventory.IsAvailable && ids.Length > 0)
            rows = (await inventory.ReadAsync(null, null, ct, ids)).Rows;
        return new(batches, totals, page, size, items, rows, DateTime.UtcNow);
    }
}
