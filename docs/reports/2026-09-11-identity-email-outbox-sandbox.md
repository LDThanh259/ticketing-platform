# Identity Email Outbox Sandbox Report - 2026-09-11

## Branch/Commit

- Branch: `identity-email-outbox-sandbox`
- Implementation commit: `c484c7f`

## Root Cause

Identity production email actions wrote `identity.email_confirmation_requested` and `identity.password_reset_requested` into legacy `outbox_events`, while the active `OutboxWorker` only claims `outbox_messages`. The notification consumers were registered behind `RoutingOutboxPublisher`, so pending legacy rows never reached `IdentityAccountEmailConsumer`.

## Changes

- `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs`
  - Register/resend/forgot-password now enqueue identity email events via `IOutboxRepository`.
  - Register writes the confirmation message on the same `AuthDbContext` PostgreSQL transaction used to create the user/public user.
- `production/backend/src/Ticketing.Api/Program.cs`
  - Startup outbox bootstrap now idempotently backfills pending identity email rows from `outbox_events` into `outbox_messages`.
  - Copied legacy rows are marked `published` only after insertion succeeds.
- `production/tests/IdentityAccountApiSmokeTests.cs`
  - API smoke coverage for register and forgot-password accepted responses.
- `production/tests/Ticketing.InventoryBooking.Tests/RoutingOutboxPublisherTests.cs`
  - Identity email replay test proving inbox idempotency skips a previously processed consumer.

## Migration/SQL

Backfill runs in the existing `EnsureInboxOutboxTablesAsync` startup SQL:

- Source: pending `outbox_events` for `identity.email_confirmation_requested` and `identity.password_reset_requested`.
- Target: `outbox_messages` with the same `id`, `event_type`, payload JSON, retry count, and `aggregate_id` from payload `userId`.
- Idempotency: skips rows when `outbox_messages.id` already exists.
- Rollback: delete the copied `outbox_messages` rows by legacy ids and set matching `outbox_events.status='pending', published_at=NULL` if a rollback is required before worker delivery.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q -m:1 -nodeReuse:false`
  - Passed.
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q -m:1 -nodeReuse:false`
  - Passed: 275/275.
  - Existing warning: `MigrationCutoverTests.cs(88,9)` xUnit2029.
- `dotnet test production/tests/Ticketing.InventoryBooking.Tests/Ticketing.InventoryBooking.Tests.csproj --nologo -v q -m:1 -nodeReuse:false --filter RoutingOutboxPublisherTests`
  - Passed: 7/7.
- `git diff --check`
  - Passed; only CRLF conversion warnings for existing working-copy settings.

## Docker/PostgreSQL Evidence

- `docker compose -f production/docker-compose.yml ps`
  - `ticketing-api`: healthy after backend restart.
  - `ticketing-frontend`: running.
  - `ticketing-postgres`: healthy.
  - `ticketing-rabbitmq`: healthy.
- Backend logs after restart:
  - `Outbox worker started.`
  - `Dispatching outbox identity.email_confirmation_requested to consumer notification:identity-email-confirmation`.
  - `Email sent successfully ... via Brevo API`.
- Metadata-only PostgreSQL query after restart:
  - `outbox_events`: `identity.email_confirmation_requested` count 1, status `published`.
  - Fresh `outbox_messages` identity confirmation row: `published=true`, `attempts=1`, `has_last_error=false`.
  - `inbox_messages` has `notification:identity-email-confirmation` count 1.
  - Three older rows remain pending from earlier failed retries before the valid key was injected.

## Brevo Sandbox

- Unit test confirms sandbox payload includes `headers: { "X-Sib-Sandbox": "drop" }`.
- Backend container config check: API key present, sender present, `sandbox=true`.
- Brevo account check inside backend container returned `account_http_status=200`.
- Direct sandbox smoke inside backend container returned `send_http_status=201 messageId_present=true`.
- Fresh register through the app returned `202 Accepted`; the outbox worker published it and the notification inbox recorded the consumer.
- Delivery is **PASS for sandbox**. The sandbox header drops delivery, so no real recipient email is expected.

## Remaining Risk

- Three old outbox rows failed while an invalid/missing Brevo key was configured; they are still pending until their retry backoff matures or they are handled manually.
- No production-ready claim: staging, two-replica outbox worker behavior, and rollback rehearsal were not exercised in this run.

## Staging/Go-Live Gates

- Confirm a fresh register creates `outbox_messages`, not `outbox_events`.
- Confirm worker publishes and `inbox_messages` records `notification:identity-email-confirmation`.
- Rehearse rollback and two-replica worker behavior before staging/go-live.
