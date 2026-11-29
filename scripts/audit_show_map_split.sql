-- Read-only post-expand audit. Run against the intended application database after migrations.
-- Example: psql "$CONNECTION_STRING" -v ON_ERROR_STOP=1 -f scripts/audit_show_map_split.sql
-- Preserve the output with the deployment record; never include credentials in reports.
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;

SELECT 'show_maps' AS entity, count(*) AS rows FROM show_maps
UNION ALL SELECT 'show_map_images', count(*) FROM show_map_images
UNION ALL SELECT 'show_map_sections', count(*) FROM show_map_sections
UNION ALL SELECT 'show_map_seats', count(*) FROM show_map_seats
UNION ALL SELECT 'ticket_type_seat_allocations', count(*) FROM ticket_type_seat_allocations
UNION ALL SELECT 'order_item_seat_allocations', count(*) FROM order_item_seat_allocations
UNION ALL SELECT 'active_order_seat_allocations', count(*) FROM order_item_seat_allocations WHERE "ReleasedAt" IS NULL
UNION ALL SELECT 'tickets', count(*) FROM tickets;

-- Must be empty. A missing historical snapshot must be repaired explicitly, never rebuilt from today's venue.
SELECT s."Id" AS show_id, s."MapVersionId" AS legacy_version, e."Status"
FROM shows s JOIN events e ON e."Id" = s."EventId"
LEFT JOIN show_maps sm ON sm."ShowId" = s."Id"
WHERE sm."ShowId" IS NULL AND (s."MapVersionId" IS NOT NULL
    OR (e."Mode" = 'Offline' AND e."Status" IN ('PendingReview', 'Published', 'Completed') AND s."Status" <> 'Cancelled'));

-- Must be empty for unedited backfilled copies. JSON version/update timestamps are writer metadata.
SELECT sm."ShowId" AS changed_initial_snapshot
FROM show_maps sm JOIN shows s ON s."Id" = sm."ShowId"
JOIN map_versions mv ON mv."Id" = s."MapVersionId"
WHERE sm."Revision" = 1
  AND (sm."SnapshotJson" - 'version' - 'updatedAt') IS DISTINCT FROM (mv."SnapshotJson" - 'version' - 'updatedAt');

-- Each discrepancy count must be zero.
WITH expected_sections AS (
    SELECT m."ShowId", (s->>'id')::uuid AS id, s->>'name' AS name,
        CASE (s->>'type')::int WHEN 0 THEN 'Ga' WHEN 1 THEN 'Seated' ELSE 'Invalid' END AS type,
        (s->>'gaCapacity')::int AS capacity
    FROM show_maps m CROSS JOIN LATERAL jsonb_array_elements(m."SnapshotJson"->'sections') s
), expected_seats AS (
    SELECT m."ShowId", (seat->>'id')::uuid AS id, (section->>'id')::uuid AS section_id,
        map_row->>'rowLabel' AS row_label, seat->>'seatNumber' AS seat_number, (seat->>'isActive')::boolean AS active
    FROM show_maps m CROSS JOIN LATERAL jsonb_array_elements(m."SnapshotJson"->'sections') section
    CROSS JOIN LATERAL jsonb_array_elements(section->'rows') map_row
    CROSS JOIN LATERAL jsonb_array_elements(map_row->'seats') seat
), expected_images AS (
    SELECT "ShowId", "SnapshotJson"->>'mapImageUrl' AS url,
        coalesce(("SnapshotJson"->>'mapImageRotation')::int, 0) AS rotation
    FROM show_maps WHERE nullif("SnapshotJson"->>'mapImageUrl','') IS NOT NULL
)
SELECT 'section_projection_mismatches' AS check_name, count(*) AS discrepancies
FROM expected_sections j FULL JOIN show_map_sections r ON r."ShowId" = j."ShowId" AND r."SectionId" = j.id
WHERE j.id IS NULL OR r."SectionId" IS NULL OR (j.name,j.type,j.capacity) IS DISTINCT FROM (r."Name",r."Type",r."GaCapacity")
UNION ALL SELECT 'seat_projection_mismatches', count(*)
FROM expected_seats j FULL JOIN show_map_seats r ON r."ShowId" = j."ShowId" AND r."SeatId" = j.id
WHERE j.id IS NULL OR r."SeatId" IS NULL OR (j.section_id,j.row_label,j.seat_number,j.active)
    IS DISTINCT FROM (r."SectionId",r."RowLabel",r."SeatNumber",r."IsActive")
UNION ALL SELECT 'image_projection_mismatches', count(*)
FROM expected_images j FULL JOIN show_map_images r ON r."ShowId" = j."ShowId"
WHERE j."ShowId" IS NULL OR r."ShowId" IS NULL OR (j.url,j.rotation,0) IS DISTINCT FROM (r."ImageUrl",r."Rotation",r."DisplayOrder");

SELECT t."Id" AS invalid_ticket_mode FROM ticket_types t
WHERE (t."SalesMode" = 'Mapped') IS DISTINCT FROM (t."SeatMapSectionId" IS NOT NULL)
    OR (t."SalesMode" <> 'Mapped' AND EXISTS (SELECT 1 FROM ticket_type_seat_allocations a WHERE a."TicketTypeId" = t."Id"));

SELECT a.* FROM ticket_type_seat_allocations a
LEFT JOIN ticket_types t ON (t."ShowId",t."Id",t."SeatMapSectionId") = (a."ShowId",a."TicketTypeId",a."SectionId")
LEFT JOIN show_map_seats s ON (s."ShowId",s."SeatId",s."SectionId") = (a."ShowId",a."SeatDefinitionId",a."SectionId")
WHERE t."Id" IS NULL OR s."SeatId" IS NULL OR NOT s."IsActive";

SELECT "ShowId", "InventoryUnitId", count(*) AS active_allocations
FROM order_item_seat_allocations WHERE "ReleasedAt" IS NULL
GROUP BY "ShowId", "InventoryUnitId" HAVING count(*) > 1;

SELECT a."Id" AS allocation_wrong_show_or_ticket
FROM order_item_seat_allocations a JOIN order_items i ON i."Id" = a."OrderItemId"
JOIN orders o ON o."Id" = i."OrderId" JOIN holds h ON h."Id" = o."HoldId"
LEFT JOIN inventory_units u ON u."Id" = a."InventoryUnitId"
WHERE u."Id" IS NULL OR a."ShowId" <> h."ShowId" OR a."ShowId" <> u."ShowId" OR i."TicketTypeId" <> u."TicketTypeId";

SELECT t."Id" AS ticket_snapshot_mismatch FROM tickets t
JOIN order_items i ON i."Id" = t."OrderItemId" JOIN orders o ON o."Id" = i."OrderId"
JOIN holds h ON h."Id" = o."HoldId"
LEFT JOIN order_item_seat_allocations a ON a."OrderItemId" = t."OrderItemId" AND a."TicketOrdinal" = t."Ordinal"
WHERE t."ShowId" <> h."ShowId" OR (a."Id" IS NOT NULL AND
    (t."ShowId",t."InventoryUnitId",t."SeatLabel",t."SectionId") IS DISTINCT FROM
    (a."ShowId",a."InventoryUnitId",a."SeatLabel",a."SectionId"));

-- Informational: NULL provenance is intentional when a historical template revision cannot be proven.
SELECT count(*) AS maps_without_proven_template_revision FROM show_maps WHERE "SourceVenueMapRevision" IS NULL;
COMMIT;
