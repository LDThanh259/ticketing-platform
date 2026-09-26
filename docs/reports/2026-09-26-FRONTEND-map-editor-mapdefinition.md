# FRONTEND Map Editor aligned with MapDefinition

**Date:** 2026-09-26
**Scope:** FRONTEND-008 through FRONTEND-012
**Branch:** `frontend-map-editor-mapdefinition`

## Delivered

- The organizer editor reads the show-assigned immutable map snapshot when one exists and uses the venue live map for the replace-all concurrency revision. Saves use the MapDefinition venue endpoint with both `If-Match` and `expectedVersion`. Catalog remains authoritative for ticket type section/show/venue validation.
- Client validation checks section names and IDs, stable section identity, polygon geometry, coordinate bounds, seat layout and IDs/numbers, GA capacity, and MapDefinition section/row/seat limits before save.
- Preview uses the same editor-to-request conversion as save, preserving inactive seats, explicit positions, and detailed layouts. Four background rotations transform polygons and positioned seats through the effective canvas dimensions.
- JSON files declare `format` and `schemaVersion`; import rejects oversized files, unsupported schema, foreign venue/IDs, invalid payloads, and stale revisions. Import only marks the draft dirty; it does not publish. Detailed seat identities, state, coordinates, and image rotation round-trip.
- The relink queue maps new section IDs from the saved MapDefinition response and removes a ticket only after a matching Catalog response. Failures remain dirty and retryable. Published/used venue maps are locked with a reason; expired or missing media is reported in the editor. Dirty drafts trigger `beforeunload`.

## Verification

- `npm run build` — passed. Vite reported the existing large-chunk advisory for the main bundle.
- `npm test -- --run` — passed, 22 files and 230 tests, including 35 `MapEditorPage` tests and validation/import-export/model suites.
- Playwright/canvas smoke — not run; `production/frontend/package.json` has no browser smoke script or Playwright dependency.
- `git diff --check` — see final verification for this report update.

## Operational note

MapDefinition and Catalog enforce authorization, venue scope, published-map immutability, concurrency, and ticket type section validity server-side. The client lock is an early UI hint; if the optional Catalog read is unavailable, the MapDefinition conflict response remains authoritative.
