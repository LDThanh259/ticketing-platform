# Inventory constraint rollout

`HardenInventoryConstraints` adds the new inventory checks as `NOT VALID`. PostgreSQL
enforces them for new or updated rows immediately; validation of rows already in the
database is a separate operator step. The Booking index migration uses `CREATE INDEX
CONCURRENTLY` and can leave an invalid index after an interrupted deployment.

## Before rollout

Run these read-only checks against a recent production copy. Investigate and repair any
rows returned before validating the constraints; this runbook does not repair inventory
automatically.

```sql
-- New nonnegative bucket check and the existing capacity check.
SELECT "Id", "HeldQuantity", "SoldQuantity", "SellableCapacity"
FROM "inventory_buckets"
WHERE "HeldQuantity" < 0 OR "SoldQuantity" < 0 OR "SellableCapacity" < 0
   OR "HeldQuantity" + "SoldQuantity" > "SellableCapacity";

-- New seat/hold metadata check.
SELECT "Id", "Status", "ActiveHoldId", "HoldExpiresAt"
FROM "inventory_units"
WHERE ("Status" = 'Held' AND ("ActiveHoldId" IS NULL OR "HoldExpiresAt" IS NULL))
   OR ("Status" <> 'Held' AND "ActiveHoldId" IS NOT NULL);

-- The GA counter must equal all unreleased reservations, including expired ones
-- that the expiry worker has not reclaimed yet.
SELECT b."Id", b."HeldQuantity",
       COALESCE(SUM(h."Quantity") FILTER (WHERE NOT h."Released"), 0) AS unreleased_quantity
FROM "inventory_buckets" b
LEFT JOIN "inventory_bucket_holds" h ON h."BucketId" = b."Id"
GROUP BY b."Id", b."HeldQuantity"
HAVING b."HeldQuantity" <> COALESCE(SUM(h."Quantity") FILTER (WHERE NOT h."Released"), 0);
```

## After the application migration

Check the validity of concurrent indexes. An empty result is expected.

```sql
SELECT indexrelid::regclass AS invalid_index
FROM pg_index
WHERE NOT indisvalid;
```

After the preflight returns no violations and any legacy discrepancies have been
resolved, validate the new checks during a controlled database change window:

```sql
ALTER TABLE "inventory_buckets"
  VALIDATE CONSTRAINT "chk_bucket_nonnegative";
ALTER TABLE "inventory_units"
  VALIDATE CONSTRAINT "chk_inventory_unit_hold_state";
```

Validation can be rerun safely. If it fails, the constraint remains installed and
continues to protect new writes; fix the returned legacy rows, then rerun validation.

For an invalid Booking index, first inspect its definition and confirm no migration is
currently building it. Drop and recreate it concurrently using the definition from
`20261010121000_AddHoldActorShowIndex`; do not use a normal blocking index build on the
live `holds` table.

The PostgreSQL migration integration test exercises both a clean database and a
populated database, including the concurrent index build and constraint validation.
It does not replace the production-copy preflight above.
