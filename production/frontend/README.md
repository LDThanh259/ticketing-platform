# Production Frontend

React + TypeScript production scaffold for the ticketing platform.

Included baseline:

- Strict TypeScript.
- Lazy-loaded seating map route.
- Protected-route shell with memory-only development token state.
- Typed API client with `Idempotency-Key`.
- Error boundary fallback.
- Konva seat map with selectable 1k/10k/50k datasets.
- Accessible seat-list fallback for keyboard users.

Required production follow-up:

- Replace the mock login with Keycloak Authorization Code + PKCE or BFF token handler.
- Add real route library, server-state library and form validation once selected by ADR.
- Capture committed FPS, memory, hit-test and bundle-size benchmark artifacts.
