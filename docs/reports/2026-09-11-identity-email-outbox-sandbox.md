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
  - `ticketing-postgres`: healthy.
  - `ticketing-rabbitmq`: not running after rebuild because host port `127.0.0.1:15672` is occupied by another RabbitMQ container.
- Backend logs after restart:
  - `Outbox worker started.`
  - `Dispatching outbox identity.email_confirmation_requested to consumer notification:identity-email-confirmation`.
- Metadata-only PostgreSQL query after restart:
  - `outbox_events`: `identity.email_confirmation_requested` count 1, status `published`.
  - `outbox_messages`: `identity.email_confirmation_requested` count 1, status `pending`.
  - message attempts 5, `published=false`, `leased=false`, `has_last_error=true`.
  - `inbox_messages` for `notification:identity%`: 0 rows.

## Brevo Sandbox

- Unit test confirms sandbox payload includes `headers: { "X-Sib-Sandbox": "drop" }`.
- Direct sandbox smoke inside backend container returned `status=401 messageId_present=false`.
- Delivery is **not PASS**. Environment/secret blocker: container has Brevo env variable names present, but Brevo rejects the current key/config and the app logs `Brevo API Key is missing or using placeholder`.

## Remaining Risk

- RabbitMQ project service could not be restarted because another container is binding `127.0.0.1:15672`; backend is healthy but RabbitMQ-dependent workers log unavailable.
- Brevo delivery remains blocked until a valid non-placeholder API key is injected into the restarted backend container.
- No production-ready claim: staging, two-replica outbox worker behavior, and rollback rehearsal were not exercised in this run.

## Staging/Go-Live Gates

- Inject a valid Brevo sandbox key and rerun direct sandbox smoke until Brevo returns HTTP 201 with `messageId`.
- Confirm a fresh register creates `outbox_messages`, not `outbox_events`.
- Confirm worker publishes and `inbox_messages` records `notification:identity-email-confirmation`.
- Resolve RabbitMQ port conflict or compose override before full-stack staging smoke.
