# FRONTEND public catalog detail — 2026-09-17

## Summary

Implemented FRONTEND-002/003/004 public discovery against the current backend contracts, on branch `frontend-public-catalog-detail` (merged the pending `frontend-foundation-auth-routing` work into `develop` first, as agreed, and rebuilt this branch on it). Verification: `npm run build` (exit 0), `npm test` — **10 files / 124 tests passed**, `git diff --check` clean. **Nothing pushed.**

## Changes

### FRONTEND-002 — Home is API-only

- `production/frontend/src/home/HomePage.tsx` no longer imports `data/mockData`. All static sections (hero banners, featured stars, special/trending/weekend/resale, promo banners) are gone; the page groups real `GET /api/catalog/events` results by the category the organizer supplied (empty → `Chưa phân loại`, which also covers Completed events) and renders `CatalogEventCard`s that deep-link to `/event/:id`. Loading / error+retry / empty states come from existing shared components. The only remaining mock consumers are `Header` (nav labels) and marketing visuals (`HeroBanner`, `SpecialEvents`, `FeaturedStars`, `DestinationSection`), which no longer render. `mockData.ts` remains in the repo for those non-event visuals but is not merged into any production event data.
- `home/homeApi.ts` is now a thin mapper over the public DTO, keeps API errors (no swallowing), and supports `AbortSignal`.

### FRONTEND-003 — Catalog route with URL-driven filters

- `/catalog` was already mounted in `App.tsx`; the page now reads/writes `q`, `category`, `from`, `to`, `page`, `pageSize` in the URL, restoring state on reload/back and resetting `page` when filters change.
- **Explicit limitation:** the backend `GET /api/catalog/events` is unpaginated and takes no query parameters — it always returns the full Published/Completed list as `PublicEventDto[]`. Filtering/paging is therefore client-side over that single download, capped at 500 events with a UI notice that the API still returns everything. Dates use UTC-day semantics; invalid dates are rejected with a visible message; `pageSize` is clamped to 1–100.

### FRONTEND-004 — Event detail

- Rewrote `catalog/EventDetailPage.tsx` against the backend `PublicEventDto` (no `organizerId`, bank, SEO or audit fields — the previous page read `event.organizerId`, which no longer exists on the public contract and would have rendered `undefined`).
- **404 distinction:** backend returns `NotFoundException` (404 envelope) for both unknown and non-public events; the page shows a dedicated "404 — Không tìm thấy sự kiện" view for that case, and keeps server/outage failures separate with retry. A defensive client-side status re-check (status must be 2 Published / 3 Completed) covers any non-conforming response.
- Venue, seating map and media load best-effort: a failing or missing optional read never hides the event; the map section explains when no map exists. The map section now states it is reference-only geometry (the backend `GET /api/map/venues/{venueId}` is public but contains no price/availability data; `updatedAt` is currently always null).
- **Checkout CTA is disabled** with the reason "Booking/Inventory chưa được tích hợp" — backend verification found no public hold/checkout endpoint (only admin-internal hold confirm) and no FE flow, and map seats are SeatDefinition IDs, not the Booking InventoryUnit IDs. It cannot navigate anywhere.
- Media caveat: `GET /api/media/{id}/download` currently requires authentication (owner/global-reader scope; no public-asset exception), so banner/organizer/poster images will not load for anonymous visitors until Media exposes a public delivery route. The UI degrades to placeholders (card gradient fallback, `hidden` on img error) and never breaks layout. `mediaUrl` now encodes the media ID.
- Price display: `minPriceFromShows` now returns `NaN` (→ "Đang cập nhật" via a guard in `formatPrice`) instead of presenting `0` as "Miễn phí" when a public event exposes no ticket prices.

### XSS-safe rich text

- New `catalog/SafeDescription.tsx`: descriptions are parsed with `DOMParser` and rebuilt as React nodes using a fixed tag allowlist (`p, br, strong, b, em, i, u, s, ul, ol, li, blockquote, h2–h4`). All attributes, `script/style/iframe/object/embed/svg/math/template`, links and any other markup are dropped; text nodes are React-escaped. No `dangerouslySetInnerHTML` remains for API content.
- Tests in `catalog/EventDetailPage.test.tsx` use inert markers (not executable payloads) to assert: formatting is kept, attributes/handlers/frames/links are stripped, and private fields (`organizerId`, bank data) never render. No API payload-exercise harness was added: current source shows no sanitizer in the write path and no existing stored-XSS API test to extend; this is documented as an open backend gap (see below).

### Public DTO contract

- `shared/catalogApi.ts` adds `PublicTicketTypeDto`/`PublicShowDto`/`PublicEventDto` mirroring the backend records in `CatalogDtos.cs` (`ToPublicDto`); `getPublicEvents`/`getPublicEvent` and `catalogUtils` mapping now use them, so the public UI can no longer bind to organizer-only fields. Tests assert private fields are absent from the detail render.

## Test / verification evidence

- `npm run build` — pass (tsc + vite, exit 0).
- `npm test` — 124/124 passing, including new suites: `home/HomePage.test.tsx` (API-only, no-mock, error/empty), `catalog/CatalogPage.test.tsx` (real endpoint, URL paging/back/reload, caps/clamps), `catalog/EventDetailPage.test.tsx` (public DTO, 404 vs outage, safe description allowlist, no stale optional reads on event switch).
- Known tooling note: inside the workspace sandbox `npm test` fails to start (`spawn EPERM` from esbuild/vitest child-process spawn); it was run with full access and passes there. `git diff --check` — clean (no whitespace errors).

## Open items (backend-side, not fixed here)

1. Media delivery has no anonymous/public route — public banners cannot render for guests until Media gains a public-asset read.
2. No description sanitization exists in the Catalog write path; FE allowlist protects rendering, but server-side sanitization plus a stored-XSS API test is still needed.
3. Catalog search/paging should eventually move server-side; the FE already sends no unsupported query params.
4. Public checkout requires Booking hold/checkout endpoints plus seat-definition→inventory mapping before the buy CTA can be enabled.
