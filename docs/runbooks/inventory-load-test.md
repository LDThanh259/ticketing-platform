# Inventory load test

`production/load-tests/inventory-holds.k6.js` runs one iteration per VU. It obtains the
current fee quote before checkout, sends the quoted total/currency/policy version, and reports
hold, quote, order, and optional PayPal-attempt latency plus response categories.

Run it only against an isolated disposable deployment and database with synthetic accounts,
show data, and inventory. Do not use production inventory, real buyers, or VNPAY. Each VU
needs a distinct `ticketing_session` cookie value because booking limits one active hold per
actor/show. Put the raw opaque cookie values in a local JSON array and set `SESSION_FILE`;
do not commit or share that file. The script sends each value as the `ticketing_session`
cookie, first calls `/health/live` to obtain the separate `XSRF-TOKEN` cookie, then sends
the cookie value on mutations and its URL-decoded value in the `X-XSRF-TOKEN` header. This
preserves the backend double-submit CSRF contract. Set `ORIGIN` to a trusted frontend origin
when the API deployment requires an explicit browser origin.

Each array entry is the value only (no `ticketing_session=` prefix and no `Bearer` prefix),
issued by the BFF login callback for a synthetic account. `SESSION_COOKIE` is a single-value
shortcut for a one-VU run; multiple VUs require distinct sessions in `SESSION_FILE`.

`PAYMENT_MODE` defaults to `none`. Mixed mode can either stop after hold → quote → order,
or use the disposable `stub` provider for load. The stub is available only when the API runs
with `ASPNETCORE_ENVIRONMENT=Development`, `Deployment__Tier=development`, and
`Payment__LoadTestStub__Enabled=true`, while `Payment__SimulateWebhook__Enabled=false`;
startup rejects other tiers and rejects simulated-webhook mode together with the stub.
The stub returns synthetic approval URLs and keeps capture/query/refund pending. It makes no
provider network calls and cannot mark an order paid.

Use a disposable show priced in USD, EUR, or GBP for `stub` and PayPal runs. VND is not sent
to PayPal and is rejected by the stub; no currency conversion is performed. Enable the stub
only in the isolated API process, for example:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Deployment__Tier = 'development'
$env:Payment__LoadTestStub__Enabled = 'true'
$env:Payment__SimulateWebhook__Enabled = 'false'
```

The separate `paypal-sandbox` attempt smoke is limited to five VUs and requires an explicit
acknowledgement. It creates approval orders only; it does not approve, capture, refund, or
claim webhook settlement. Never use the stub configuration for a shared staging or production
deployment.

```powershell
$env:BASE_URL = 'https://staging.example.test'
$env:SHOW_ID = '<show-guid>'
$env:SESSION_FILE = 'C:\secure\ticketing-k6-sessions.json' # 1,000 distinct synthetic sessions
$env:VUS = '1000'
$env:SCENARIO = 'ga'
$env:GA_BUCKET_ID = '<bucket-guid>'
$env:PAYMENT_MODE = 'none'
k6 run production/load-tests/inventory-holds.k6.js

# 1,000 accounts contend for the supplied 100 seat IDs (10 contenders per seat).
$env:SCENARIO = 'seats'
$env:SEAT_IDS_JSON = '<JSON array containing 100 seat GUIDs>'
k6 run production/load-tests/inventory-holds.k6.js

# Mixed hold, cancellation, quote, order, and disposable provider load.
$env:SCENARIO = 'mixed'
$env:ITEM_KIND = 'ga' # or seats
$env:CANCEL_PERCENT = '50'
$env:PAYMENT_MODE = 'stub'
$env:PAYMENT_STUB_ACK = 'YES'
k6 run production/load-tests/inventory-holds.k6.js
```

For one bounded PayPal sandbox attempt per successful non-cancelled VU, use a disposable
show whose quoted currency PayPal supports (two-decimal currency; never VND). Verify the API
is configured with `PayPal__BaseUrl=https://api-m.sandbox.paypal.com`; keep client secrets
outside the command history and report only that sandbox configuration was checked. Use
between one and five synthetic accounts, run once, and do not loop or rerun to increase
provider traffic:

```powershell
$env:VUS = '1'
$env:SCENARIO = 'mixed'
$env:ITEM_KIND = 'ga' # or seats
$env:CANCEL_PERCENT = '0'
$env:PAYMENT_MODE = 'paypal-sandbox'
$env:PAYPAL_SANDBOX_ACK = 'YES'
k6 run production/load-tests/inventory-holds.k6.js
```

Record the payment evidence by stage:

| Case | Evidence to report |
| --- | --- |
| Mixed load with `PAYMENT_MODE=none` | Orders created; no payment attempt was made. |
| Mixed load with `PAYMENT_MODE=stub` | Synthetic approval URL count; provider calls are local and no attempt can settle as paid. |
| Bounded `paypal-sandbox` run | Count of attempts returning `provider=PayPal` and `redirectUrl`; this proves approval-order creation only. No capture, refund, or webhook is implied. |
| Buyer approval, capture, and webhook | A separate sandbox buyer approval followed by the app return/capture flow and verified PayPal webhook. Record each step and final order/attempt state; mark NOT RUN unless exercised. |

The script fails its k6 checks and exit status on unexpected responses or assertion failures.
Expected inventory sold-out, rate-limit, and quote-to-order `PRICE_CHANGED` responses have
separate counters and stage tags. `PRICE_CHANGED` stops that iteration before order/payment
success is reported. Report those counters instead of folding them into a success count.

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

For each run, record the UTC+07 timestamp, commit, isolated environment, database size,
available seat/GA capacity, VUs, scenario, item kind, and `PAYMENT_MODE` (`none`, `stub`, or
bounded PayPal sandbox). Capture `http_reqs` rate as measured RPS; hold/quote/order/payment
attempt p95 and p99; the sold-out, rate-limited, validation, upstream, price-changed, and
unexpected response counters; and the three SQL audit results. Do not infer an SLA while Q4
is open. Mark VNPAY sandbox checks DEFERRED because no sandbox is available, not PASS or
SKIP.

On a disposable copy of the same-sized database, run `EXPLAIN (ANALYZE, BUFFERS)` for the
seat reservation UPDATE, GA reservation CTE, seat expiry UPDATE, and GA expiry CTE in
`InventoryReservationService.cs`. These statements mutate data: wrap each explain in a
transaction and `ROLLBACK`; do not run them against live inventory.
