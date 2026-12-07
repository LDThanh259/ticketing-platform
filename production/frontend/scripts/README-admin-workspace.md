# Admin workspace preview

This server is a local, explicitly labeled **Dữ liệu minh họa** preview. It never forwards API requests to Vite or a backend. Preview-only fetch routing also keeps an absolute `VITE_API_BASE_URL` on this local origin and blocks other fetch writes. All API responses come from `admin-workspace-fixtures.cjs`; unknown paths return a visible 501 error. Every write (POST/PUT/PATCH/DELETE, including save/send/replay/refund) returns 405 and leaves illustrative data unchanged.

Run the existing Vite application on port 5173, then run the preview in another terminal:

```powershell
npm run dev
npm run preview:admin
```

Open [Admin preview](http://127.0.0.1:5174/admin/dashboard). The preview selects the `workspace` theme in this isolated origin. The application source, permissions, CSRF/cookies and business handlers are the same as normal development. The preview session and API data are illustrative.

The banner can switch `data`, `design`, `empty`, `error`, `loading`, `readonly`, `limited` or `mfa` scenarios. A direct URL can also choose the scenario, for example [empty payment queue](http://127.0.0.1:5174/admin/payment-review?previewState=empty). Scenario selection is stored only in the local preview cookie. `loading` delays data responses for 2.5 seconds; it does not simulate an indefinitely hung request.

The preview binds only to 127.0.0.1. `WORKSPACE_VITE_URL` can change its upstream only to another local HTTP Vite server; `WORKSPACE_PREVIEW_PORT` defaults to 5174. No real authentication or production access is used.

To reproduce the screenshots and layout checks, make Playwright available via `PLAYWRIGHT_MODULE_PATH` (absolute module folder) or `NODE_PATH` (the Codex bundled Node module folder), then run:

```powershell
npm run verify:admin
```

The verifier uses installed Chrome by default (`WORKSPACE_BROWSER_CHANNEL=msedge` selects Edge). It checks all 18 existing routes at 1440, 1024, 390 and 320px, saves screenshots and `browser-results.json` to `docs/reports/admin-workspace-2026-12-07`, then captures selected empty/error/loading/read-only/MFA states. It also checks the mobile preview draft, readonly channel inspection, drawer Escape/focus restoration, and rejected preview saves. These results validate browser UI with illustrative data, not backend integration or production authorization.

Optional verifier filters: `WORKSPACE_VERIFY_WIDTHS=390`, `WORKSPACE_VERIFY_ROUTES=orders,notification-config` and `WORKSPACE_REPORT_NAME=browser-subset-results.json`. Filtered runs should use a distinct report name so the full acceptance report remains available.

Additional popup/text-enlargement evidence: `node scripts/verify-admin-workspace-overlays.cjs`. This captures notification compose/detail and device registration at desktop/mobile widths, verifies native dialog dismissal, and checks layout with text enlarged to 200%.


The optional `design` scenario matches the data/state shown in the current `.pen` dashboard/orders/payment-review frames: 15 events (9 published, 2 drafts, 3 completed, 1 cancelled, none pending), six expired VND450,000 orders with 0/1 tickets issued and missing payment data, and an empty review queue. The first order has no payment attempt. `data` remains the mixed-state regression dataset. The comparison page uses the existing API page size25, so all six orders appear on one page; the design depicts four rows and two pages. The frontend does not invent a different backend page size or extra total KPIs to reproduce that illustration.


Additional reproducible checks (use the same Playwright module setup):

```powershell
node scripts/verify-admin-workspace-comparison.cjs
node scripts/verify-admin-workspace-identity.cjs
node scripts/verify-admin-workspace-operations.cjs
node scripts/verify-admin-workspace-organizer.cjs
```

The identity checker covers five routes, drawer/menu/dialog keyboard behavior and text enlargement. The operations checker uses a pending illustrative event with a show, VIP ticket and sanitized rich text to exercise the detail tabs and review dialogs, plus audit and outbox dialogs. The Organizer checker uses a scoped illustrative session to check dark theme isolation, event order operations and organization headers. It cancels every business confirmation. These checkers stay on local preview and reject business writes.
