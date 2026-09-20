# FRONTEND public catalog detail — reconciliation 2026-09-19

## Summary

FRONTEND-002/003/004 are implemented in code and covered by local tests, but are **not completed**: no runtime or staging evidence exists yet. Local acceptance passed:

- `npm run build`
- `npm test` — **10 files / 125 tests passed**
- backend API build
- Catalog tests — **34 passed**
- Media tests — **89 passed**

## FRONTEND-002 — Home is API-only

- `HomePage.tsx` renders public catalog API data only, groups by server category, and uses `Chưa phân loại` for empty categories. It no longer merges event mock data.
- Loading, retryable error and empty states are explicit. Cards deep-link to the real event ID.
- Evidence: `HomePage.test.tsx` and the frontend build/test pass.
- Gate: staging smoke through the real API/reverse proxy is still required.

## FRONTEND-003 — Catalog filters and paging

- `/catalog` persists `q`, `category`, `from`, `to`, `page`, and `pageSize` in the URL.
- `GET /api/catalog/events` now applies title/category/date filters and paging server-side, then returns `PagedResult<PublicEventDto>` (`items`, `totalCount`, `pageNumber`, `pageSize`, `totalPages`, `hasNext`, `hasPrevious`).
- `pageSize` is bounded to 1–100. Date ranges use inclusive UTC-day semantics; malformed or reversed dates are surfaced to the user.
- Evidence: `CatalogPage.test.tsx` and `PublicEventSearchTests` cover URL state, filtering, totals, page boundaries and the size cap.
- Gate: PostgreSQL query-plan/index and staging latency checks remain open; local InMemory tests are not a staging substitute.

## FRONTEND-004 — Event detail, media and rich text

- Detail reads the public DTO, distinguishes 404/not-public from outage, and keeps optional venue/map/media failures from hiding the event.
- Checkout remains disabled because Booking hold/checkout and seat-definition → inventory-unit mapping are not available.
- **Media policy:** anonymous reads are allowed only for `Ready` image assets owned by `Catalog`, marked `Visibility=Public`, whose event is currently `Published` or `Completed`. Event banner, mobile banner, organizer logo and ticket-type image references are validated as ready images before attachment. Documents, deleted/private assets and owner-protected reads remain restricted. `PublicMediaReadTests` and `ErrorResponseContractTests` cover service/controller behavior; staging reverse-proxy evidence is still open.
- **Sanitizer evidence:** the backend sanitizes descriptions in `Event.Create` and `UpdateDetails` using an allowlist of tags, attributes and URL schemes. `EventSanitizerTests` covers create, update, persistence and public DTO output. `SafeDescription` independently rebuilds frontend nodes from an allowlist and does not use `dangerouslySetInnerHTML`.
- Open sanitizer gate: add HTTP/integration coverage and decide how to clean descriptions written before the sanitizer.

## Public DTO contract

`PublicEventDto`, `PublicShowDto` and `PublicTicketTypeDto` exclude organizer, banking, audit and seat-map linkage fields. Frontend detail tests verify that private fields do not render.

## Acceptance evidence and open gates

The commands requested for final acceptance passed locally on 2026-09-19:

```text
git diff --check
cd production/frontend; npm run build; npm test
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -m:1 -nodeReuse:false
dotnet test production/tests/Modules/Ticketing.Catalog.Tests/Ticketing.Catalog.Tests.csproj --nologo -m:1 -nodeReuse:false
dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --nologo -m:1 -nodeReuse:false
```

Remaining gates before marking these IDs completed:

1. Anonymous catalog/detail/media smoke through staging, with status, response, asset and correlation-ID evidence.
2. PostgreSQL-backed paging/filtering and performance verification.
3. HTTP-level sanitizer test plus a legacy-description cleanup decision.
4. Booking hold/checkout and seat-definition → inventory mapping before enabling purchase.
