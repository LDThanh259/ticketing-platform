# Backend FE Foundation — OIDC registration and login routing

## Scope and pre-edit evidence

Follow-up to [frontend foundation report](2026-09-17-FRONTEND-foundation-auth-routing.md), gaps 5 and 8. Read ponytail, relevant Identity migration/runbook/API contract docs, frontend auth/session docs, actual React login/resume code and nginx routing before editing.

- The requested `Modules/Ticketing.Identity/Infrastructure/Program.cs` does not exist. Actual seed: `production/backend/src/Ticketing.Api/Program.cs`, `BuildOpenIddictApplicationDescriptors` (original lines 399–411). It unconditionally registered localhost ports 5173/5174/3000 callbacks. It registered **no** post-logout URIs (not hardcoded logout values).
- `BootstrapPersistenceAsync` calls seed only with PostgreSQL and startup migrations enabled. Existing applications are updated through `manager.UpdateAsync(existing, descriptor)`, so the configured URI set replaces stale registrations when this seed actually runs.
- Original `OpenIddictController.Authorize` challenged `ticketing_auth` with `/auth/login?continueUrl=<authorize request>`. Cookie `LoginPath` was also `/auth/login`. `AuthController.Login` owns that endpoint and always starts new state/PKCE, not credential UI: anonymous authorization loops through kickoff.
- Actual FE `AuthPage.tsx:27` reads `redirect`; `AuthLoginPanel.tsx:65,72,98` submits credentials/MFA then calls `startSsoLogin(target)`. `accountApi.ts:81–94` starts a **new** BFF OIDC flow. It does not resume a `continueUrl`. Passing the original authorize URL as `redirect` would cause a stale second authorization after that new flow.
- nginx proxies `/auth/`; bare `/auth` needs an exact SPA location to prevent nginx's proxy-prefix trailing-slash redirect.

## Changes

- `AuthServerOptions.cs`: explicit `AllowedRedirectUris` and optional `AllowedPostLogoutRedirectUris`; startup validation requires a nonempty callback list, absolute HTTPS outside Development, no wildcard/credentials/fragment. HTTP allowed only in Development.
- `IdentityModuleExtensions.cs`: invokes validation, changes cookie login route to `/auth` with parameter `redirect` (not BFF kickoff).
- `Ticketing.Api/Program.cs`: descriptor URI sets now come exclusively from those configuration lists; PKCE and existing permissions unchanged.
- `Ticketing.Api/appsettings.json`: moves the three existing Development callbacks out of seed code into configuration; post-logout list defaults empty.
- `Api/OpenIddictController.cs`: anonymous authorization redirects directly to `Frontend:BaseUrl` + `/auth?redirect=<SPA destination>`. Destination is recovered only from protected `oidc_login` with matching state, rechecked against existing return allowlist and reduced to path/query/fragment. Invalid/missing/mismatched state falls back to `/`. No authorization URL/state/verifier is handed to React; authenticated authorization is unchanged. FE restarts OIDC after successful credential/MFA login as before.
- `production/frontend/nginx.conf`: one exact `/auth` SPA location. No React changes, `/auth/login` remains backend kickoff, no server started.
- Identity migration OIDC paragraph and deployment runbook now describe actual resume behavior, URI configuration, array override semantics and seed gating.

No AccountService/AccountController/manual-JSON controllers, unrelated modules or `poC/MapEditor` were edited by this task. Concurrent agents' shared-tree changes are not part of this report.

## Regression checks

- Extended `production/tests/OpenIddictServerFoundationTests.cs`: only configured callback/logout registrations, unsafe URI rejection in both lists, required callback/optional logout, Development HTTP.
- Added `production/tests/OpenIddictLoginRoutingTests.cs`: original absolute/local destination preservation (including query/hash), disallowed origin, state mismatch, tampered/missing cookie fallback, no new PKCE cookie at handoff, cookie route config, existing HTTP `/auth/login` kickoff with S256.
- `git diff --check -- <owned files>`: passed.
- Attempted `dotnet test production/tests/Ticketing.Api.Tests.csproj --no-restore --filter "FullyQualifiedName~OpenIddictServerFoundationTests" --logger "console;verbosity=minimal"`: exit 1 without output. Diagnostic `dotnet --info` returned explicit sandbox Access Denied in SDK Windows `InstallerBase` parent-process inspection. Approval/escalation disabled. **New tests were not compiled/executed in this delegated scope.** Parent may record separate execution evidence.
- Follow-up command: `dotnet test production/tests/Ticketing.Api.Tests.csproj --no-restore --filter "FullyQualifiedName~OpenIddictLoginRoutingTests|FullyQualifiedName~OpenIddictServerFoundationTests"`.
- Parent execution evidence (same working tree): full suite `dotnet test production/tests/Ticketing.Api.Tests.csproj --no-restore -m:1` passed **378/378** (incl. all new/extended tests) and the previously failing harness class passed 7/7 after a `ControllerActionDescriptor` fix; final re-run after reverting an out-of-band HTTP-pipeline test attempt: **378/378**, `git diff --check` clean. An anonymous-authorize HTTP test through the real OpenIddict server pipeline was attempted in the test host and produced HTTP 500: OpenIddict core services (EF-core stores) are not registered in the in-memory identity branch, so the server pipeline cannot run in the in-memory test host without degraded mode (production Postgres branch does register `AddCore().UseEntityFrameworkCore()`). The handoff is therefore covered by controller-level tests only; the HTTP-level authorize → SPA handoff remains a staging smoke item (matches limitation 5).

## Limitations / deployment verification

1. Configure the complete HTTPS callback list, optional logout list, `Frontend:BaseUrl`, and `Auth:AllowedReturnUrls`. .NET arrays merge by index; changing only callback index 0 leaves Development indices 1/2 and startup will reject them. Replace the full config or override all existing indices (duplicate intended HTTPS URIs collapse in the set).
2. Registrations update only when the existing startup seed runs. Deployments with migrations disabled must update reviewed OpenIddict registrations separately. No database migration or server was run here.
3. Public issuer discovery and `/connect/*` must route to backend; existing frontend nginx does not proxy them. Browser cookies/CSRF still require the supported same-host routing; cross-host issuer/BFF deployments cannot share host-only cookies and may lose destination context (safe fallback `/`).
4. Post-logout registration supports OpenIddict end-session only. Current BFF `POST /auth/logout` still returns JSON; no redirect behavior was added.
5. Tests exercise the actual controller handoff plus existing BFF HTTP kickoff but do not replace browser/PostgreSQL full login→code→callback smoke or nginx runtime validation. Other foundation gaps (claims, MFA payload, manual JSON) remain separate ownership.
