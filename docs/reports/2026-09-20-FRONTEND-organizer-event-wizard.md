# Frontend Organizer Event Wizard Verification

Date: 2026-09-20

## API and contract used

- Organizer event list/detail: `GET /api/catalog/events/mine` and `GET /api/catalog/events/mine/{id}`.
- Event mutations: `POST /api/catalog/events/{id}/submit`, `POST /api/catalog/events/{id}/cancel`.
- Show/ticket mutations follow the existing Catalog contract: create show/ticket, and update ticket `capacity`/`seatMapSectionId` where supported.
- Map refresh uses `GET /api/map/venues/{venueId}` after save.
- Media uses `POST /api/media`, owner-scoped `GET /api/media/{id}`, and the presigned `upload-intent` → upload → confirm flow.
- Media is accepted only when `status === Ready`; owner scope is validated by the backend metadata endpoint.

## Files changed

- `production/frontend/src/createEvent/CreateEventPage.tsx`
- `production/frontend/src/createEvent/StepBasicInfo.tsx`
- `production/frontend/src/createEvent/StepReview.tsx`
- `production/frontend/src/createEvent/StepSchedule.tsx`
- `production/frontend/src/createEvent/StepVenue.tsx`
- `production/frontend/src/organizer/MyEventsPage.tsx`
- `production/frontend/src/organizer/useOrganizerEvents.ts`
- `production/frontend/src/shared/catalogApi.ts`
- `production/frontend/src/organizer/useOrganizerEvents.test.ts`
- `production/frontend/src/shared/mediaApi.test.ts`
- `production/frontend/src/createEvent/CreateEventPage.test.tsx`

## Main behavior verified

- My Events trusts the server-scoped `/events/mine` response; it does not apply an unsafe comparison between OIDC `sub` and Catalog's internal organizer ID.
- Submit/cancel refresh the list only after the server mutation succeeds.
- Published state is never set optimistically.
- Existing event fields are loaded from the real organizer API.
- Unsupported show/ticket fields are disabled; supported ticket fields persist only when changed.
- Media upload rejects non-Ready assets, foreign owner/module assets, upload failures, and expired signed URLs with explicit errors.
- Uploaded media IDs are returned only after validation and can be stored by the wizard checkpoint.

## Verification results

- `npm run build`: passed.
- `npx tsc --noEmit`: passed.
- `git diff --check`: passed.
- Focused tests: 11 passed, 0 failed.
- Full frontend suite: 146 passed, 0 failed.

## Known limitations

- The backend currently has no update endpoint for persisted show times or immutable ticket detail fields, so those controls remain locked.
- The current backend contract does not expose a generic event `expectedVersion` token; no client token was invented.
- The Vite bundle still reports an existing large-chunk warning; the build succeeds.
