# Production Frontend

React + TypeScript production scaffold for the ticketing platform.

Included baseline:

- Strict TypeScript.
- Lazy-loaded seating map route.
- Protected-route shell with BFF session hydration from `/api/v1/session`.
- Typed API client with `Idempotency-Key` and cookie credentials.
- Error boundary fallback.
- Konva seat map with selectable 1k/10k/50k datasets.
- Accessible seat-list fallback for keyboard users.

Required production follow-up:

- Point Keycloak client at BFF callback with PKCE public/confidential client settings.
- Add real route library, server-state library and form validation once selected by ADR.
- Capture committed FPS, memory, hit-test and bundle-size benchmark artifacts.
