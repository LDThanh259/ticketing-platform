using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Infrastructure.Persistence;

namespace Ticketing.Catalog.Application.Queries;

public sealed record ImportInventoryRow(Guid EventId, string? SourceId, Guid? ShowId, Guid? TicketTypeId,
    string? Layout, int? Capacity, int? BucketCapacity, int UnitCount, string[] Issues,
    DateTime? ShowStartAt, string? TicketName);

public sealed record ImportInventoryReport(List<ImportInventoryRow> Rows, Guid? NextAfter)
{
    public int IssueRows => Rows.Count(row => row.Issues.Length > 0);
}

public sealed class ImportInventoryQuery(CatalogDbContext db)
{
    public bool IsAvailable => db.Database.IsNpgsql();

    // One statement keeps Catalog, allocations and Inventory on the same PostgreSQL snapshot.
    public async Task<ImportInventoryReport> ReadAsync(Guid? eventId, Guid? after, CancellationToken ct,
        Guid[]? eventIds = null)
    {
        var rows = await db.Database.SqlQuery<ImportInventoryRow>($"""
            WITH page AS (
                SELECT "Id","Mode" FROM events
                WHERE "Status"='Published'
                  AND (CAST({eventIds} AS uuid[]) IS NULL OR "Id" = ANY(CAST({eventIds} AS uuid[])))
                  AND (CAST({eventId} AS uuid) IS NULL OR "Id"={eventId})
                  AND (CAST({after} AS uuid) IS NULL OR "Id">{after})
                ORDER BY "Id" LIMIT 50
            )
            SELECT e."Id" AS "EventId", r.source_id AS "SourceId", s."Id" AS "ShowId",
                   t."Id" AS "TicketTypeId", k.layout AS "Layout", t."Capacity",
                   s."StartAt" AS "ShowStartAt", t."Name" AS "TicketName",
                   b."SellableCapacity" AS "BucketCapacity", u.n AS "UnitCount",
                   array_remove(ARRAY[
                     CASE WHEN s."Id" IS NULL THEN 'no_active_show'
                          WHEN t."Id" IS NULL THEN 'no_active_ticket' END,
                     CASE WHEN s."Id" IS NOT NULL AND (e."Mode"='Offline' OR t."SalesMode"='Mapped')
                          AND (m."ShowId" IS NULL OR jsonb_typeof(m."SnapshotJson") <> 'object')
                          THEN 'invalid_map' END,
                     CASE WHEN t."Id" IS NOT NULL AND k.layout IS NULL THEN 'invalid_section_or_mode' END,
                     CASE WHEN t."Capacity"<=0 OR t."Capacity">sec."GaCapacity" THEN 'invalid_capacity' END,
                     CASE WHEN k.layout='Ga' AND b."Id" IS NULL THEN 'missing_bucket'
                          WHEN k.layout='Ga' AND b."SellableCapacity"<>t."Capacity" THEN 'bucket_capacity'
                          WHEN k.layout='Seated' AND b."Id" IS NOT NULL THEN 'unexpected_bucket' END,
                     CASE WHEN b."SoldQuantity"<0 OR b."HeldQuantity"<0 OR
                          b."SoldQuantity"::bigint+b."HeldQuantity">b."SellableCapacity" THEN 'bucket_counters' END,
                     CASE WHEN k.layout='Ga' AND (u.n>0 OR a.n>0) THEN 'unexpected_seats'
                          WHEN k.layout='Seated' AND (a.n<>t."Capacity" OR a.active<>a.n)
                          THEN 'seat_allocation' END,
                     CASE WHEN k.layout='Seated' AND (u.n<>t."Capacity" OR u.matched<>u.n)
                          THEN 'seat_inventory' END
                   ],NULL) AS "Issues"
            FROM page e
            LEFT JOIN ticketbox_import_sources r ON r.event_id=e."Id" AND r.provider='ticketbox.vn'
            LEFT JOIN shows s ON s."EventId"=e."Id" AND s."Status" IN ('Scheduled','Ongoing')
            LEFT JOIN ticket_types t ON t."ShowId"=s."Id" AND t."Status"<>'Closed'
            LEFT JOIN show_maps m ON m."ShowId"=s."Id"
            LEFT JOIN show_map_sections sec ON sec."ShowId"=s."Id" AND sec."SectionId"=t."SeatMapSectionId"
            CROSS JOIN LATERAL (SELECT CASE WHEN t."SalesMode"='GeneralAdmission' THEN 'Ga'
                WHEN t."SalesMode"='Mapped' THEN sec."Type" END AS layout) k
            LEFT JOIN inventory_buckets b ON b."ShowId"=s."Id" AND b."TicketTypeId"=t."Id"
            CROSS JOIN LATERAL (
                SELECT count(*)::int n, count(ms."SeatId")::int active
                FROM ticket_type_seat_allocations x
                LEFT JOIN show_map_seats ms ON ms."ShowId"=x."ShowId" AND ms."SeatId"=x."SeatDefinitionId"
                    AND ms."SectionId"=t."SeatMapSectionId" AND ms."IsActive"
                WHERE x."ShowId"=s."Id" AND x."TicketTypeId"=t."Id"
            ) a
            CROSS JOIN LATERAL (
                SELECT count(*)::int n, count(x."SeatDefinitionId")::int matched
                FROM inventory_units i
                LEFT JOIN ticket_type_seat_allocations x ON x."ShowId"=i."ShowId"
                    AND x."TicketTypeId"=i."TicketTypeId" AND x."SeatDefinitionId"=i."SeatDefinitionId"
                WHERE i."ShowId"=s."Id" AND i."TicketTypeId"=t."Id"
            ) u
            ORDER BY e."Id",s."Id",t."Id"
            """).ToListAsync(ct);
        return new(rows, rows.Select(x => x.EventId).Distinct().Count() == 50 ? rows[^1].EventId : null);
    }
}
