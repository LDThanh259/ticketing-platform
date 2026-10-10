# Payment data retention

## Current policy

- Do not delete `payment_attempts` or `payment_exceptions` until Finance/Accounting confirms the applicable accounting and tax retention period.
- Keep sanitized `payment_provider_events` for at least 180 days. This exceeds PayPal's three-day webhook retry window and leaves a useful dispute investigation window.
- Persist event type, attempt link, provider reference, outcome, verified amount/currency, and bounded identifiers needed for reconciliation. Do not persist raw webhook bodies, buyer contact details, or unfiltered provider responses.
- There is no automatic deletion job. When event volume makes the table expensive, partition by month and archive old partitions after the retention policy is approved.

**Review date: 2027-04-10.** Finance/Accounting should confirm the payment-record retention period and whether 180 days remains sufficient for provider disputes.

Before deploying payment-attempt constraints to an existing database, run the read-only checks in [payment-migration-preflight.sql](payment-migration-preflight.sql) against an isolated recent copy. Resolve duplicate Paid attempts and invalid amount/currency rows with an approved data correction before migration. The Paid-only index uses `CREATE UNIQUE INDEX CONCURRENTLY`; the new checks are added `NOT VALID` and then validated in the same migration.
