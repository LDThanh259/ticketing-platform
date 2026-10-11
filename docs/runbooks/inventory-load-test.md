# Inventory load test

`production/load-tests/inventory-holds.k6.js` runs one hold attempt per VU and reports
hold latency percentiles, checkout latency, payment-attempt latency, and the split between
successful holds and inventory-unavailable responses.

Use a disposable staging show backed by a production-sized PostgreSQL dataset and the
provider sandbox. The script needs one distinct account token per VU because the booking
limit is one active hold per actor/show. Keep the token file local; do not commit it.

```powershell
$env:BASE_URL = 'https://staging.example.test'
$env:SHOW_ID = '<show-guid>'
$env:TOKEN_FILE = 'C:\secure\ticketing-k6-tokens.json' # 1,000 distinct account tokens
$env:VUS = '1000'
$env:SCENARIO = 'ga'
$env:GA_BUCKET_ID = '<bucket-guid>'
k6 run production/load-tests/inventory-holds.k6.js

# 1,000 accounts contend for the supplied 100 seat IDs (10 contenders per seat).
$env:SCENARIO = 'seats'
$env:SEAT_IDS_JSON = '<JSON array containing 100 seat GUIDs>'
k6 run production/load-tests/inventory-holds.k6.js

# Mixed holds, cancellation, order creation, and sandbox payment-attempt creation.
$env:SCENARIO = 'mixed'
$env:ITEM_KIND = 'ga' # or seats
$env:CANCEL_PERCENT = '50'
$env:ACCEPTED_TOTAL_MINOR = '<matching unit price for the selected item>'
k6 run production/load-tests/inventory-holds.k6.js
```

Run these checks after each scenario, allowing two minutes for expiry workers to drain
expired rows. Each query must return no rows or zero counts.

```sql
-- 1. GA counter equals all unreleased reservations.
SELECT b."Id", b."HeldQuantity",
       COALESCE(SUM(h."Quantity") FILTER (WHERE NOT h."Released"), 0) AS unreleased_quantity
FROM "inventory_buckets" b
LEFT JOIN "inventory_bucket_holds" h ON h."BucketId" = b."Id"
GROUP BY b."Id", b."HeldQuantity"
HAVING b."HeldQuantity" <> COALESCE(SUM(h."Quantity") FILTER (WHERE NOT h."Released"), 0);

-- 2. Stable seat, Booking, and ticket mismatches.
SELECT 'held_seat_without_live_booking_hold' AS kind, COUNT(*) AS mismatches
FROM "inventory_units" u
LEFT JOIN "holds" h ON h."Id" = u."ActiveHoldId"
LEFT JOIN "hold_items" hi ON hi."HoldId" = h."Id" AND hi."InventoryUnitId" = u."Id"
WHERE u."Status" = 'Held' AND u."HoldExpiresAt" < NOW() - INTERVAL '2 minutes'
  AND (hi."Id" IS NULL OR NOT (
      (h."Status" = 'Active' AND h."ExpiresAt" > NOW() AND h."CreatedAt" <= NOW() - INTERVAL '2 minutes')
      OR EXISTS (SELECT 1 FROM "orders" o WHERE o."HoldId" = h."Id"
          AND o."Status" = 'PendingPayment' AND o."ExpiresAt" > NOW()
          AND o."CreatedAt" <= NOW() - INTERVAL '2 minutes')))
UNION ALL
SELECT 'live_seat_hold_without_matching_inventory', COUNT(*)
FROM "holds" h
JOIN "hold_items" hi ON hi."HoldId" = h."Id" AND hi."InventoryUnitId" IS NOT NULL
LEFT JOIN "inventory_units" u ON u."Id" = hi."InventoryUnitId"
WHERE h."CreatedAt" <= NOW() - INTERVAL '2 minutes'
  AND ((h."Status" = 'Active' AND h."ExpiresAt" > NOW())
    OR EXISTS (SELECT 1 FROM "orders" o WHERE o."HoldId" = h."Id"
        AND o."Status" = 'PendingPayment' AND o."ExpiresAt" > NOW()
        AND o."CreatedAt" <= NOW() - INTERVAL '2 minutes'))
  AND (u."Id" IS NULL OR u."Status" <> 'Held' OR u."ActiveHoldId" IS DISTINCT FROM h."Id")
UNION ALL
SELECT 'live_ga_hold_mismatch', COUNT(*)
FROM "holds" h
JOIN "hold_items" hi ON hi."HoldId" = h."Id" AND hi."BucketId" IS NOT NULL
LEFT JOIN LATERAL (
    SELECT COALESCE(SUM(bh."Quantity"), 0)::bigint AS quantity
    FROM "inventory_bucket_holds" bh
    WHERE bh."HoldId" = h."Id" AND bh."BucketId" = hi."BucketId" AND NOT bh."Released"
) allocated ON TRUE
WHERE h."CreatedAt" <= NOW() - INTERVAL '2 minutes'
  AND ((h."Status" = 'Active' AND h."ExpiresAt" > NOW())
    OR EXISTS (SELECT 1 FROM "orders" o WHERE o."HoldId" = h."Id"
        AND o."Status" = 'PendingPayment' AND o."ExpiresAt" > NOW()
        AND o."CreatedAt" <= NOW() - INTERVAL '2 minutes'))
  AND allocated.quantity <> hi."Quantity"
UNION ALL
SELECT 'sold_seat_missing_ticket', COUNT(*)
FROM "inventory_units" u
LEFT JOIN "tickets" t ON t."ShowId" = u."ShowId" AND t."InventoryUnitId" = u."Id"
WHERE u."Status" = 'Sold' AND (u."SoldAt" IS NULL OR u."SoldAt" < NOW() - INTERVAL '5 minutes')
  AND t."Id" IS NULL
UNION ALL
SELECT 'ticket_without_sold_seat', COUNT(*)
FROM "tickets" t
LEFT JOIN "inventory_units" u ON u."ShowId" = t."ShowId" AND u."Id" = t."InventoryUnitId"
WHERE t."InventoryUnitId" IS NOT NULL AND t."CreatedAt" <= NOW() - INTERVAL '2 minutes'
  AND (u."Id" IS NULL OR u."Status" <> 'Sold');

-- 3. Expired reservations not reclaimed by the workers.
SELECT 'expired_seat' AS kind, COUNT(*) AS overdue
FROM "inventory_units"
WHERE "Status" = 'Held' AND "HoldExpiresAt" < NOW() - INTERVAL '2 minutes'
UNION ALL
SELECT 'expired_ga' AS kind, COUNT(*)
FROM "inventory_bucket_holds"
WHERE NOT "Released" AND "ExpiresAt" < NOW() - INTERVAL '2 minutes';
```

Record the k6 p95/p99 and error split alongside the three audit results. On a disposable
copy of the same-sized database, run `EXPLAIN (ANALYZE, BUFFERS)` for the seat reservation
UPDATE, GA reservation CTE, seat expiry UPDATE, and GA expiry CTE in
`InventoryReservationService.cs`. These statements mutate data: wrap each explain in a
transaction and `ROLLBACK`; do not run them against live inventory.
