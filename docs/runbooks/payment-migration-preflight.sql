-- Run read-only against a recent isolated copy of production before applying
-- 20261010113347_EnforcePaymentAttemptInvariants. Do not run remediation here.

-- Any result means the Paid-only unique index cannot be built until reviewed.
SELECT "OrderId", count(*) AS paid_attempts
FROM payment_attempts
WHERE "Status" = 'Paid'
GROUP BY "OrderId"
HAVING count(*) > 1;

-- Any result needs a finance-approved correction before the validated checks can pass.
SELECT "Id", "AmountMinor", "Currency"
FROM payment_attempts
WHERE "AmountMinor" <= 0
   OR "Currency" NOT IN ('VND', 'USD', 'EUR', 'GBP');

-- Confirm the SQL check's allowlist matches CurrencyCatalog.Supported.
SELECT "Currency", count(*) AS attempts
FROM payment_attempts
GROUP BY "Currency"
ORDER BY "Currency";

-- Decide whether the concurrent index build is warranted from the copied table size.
SELECT pg_size_pretty(pg_total_relation_size('payment_attempts'::regclass)) AS payment_attempts_total_size;
