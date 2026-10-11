# FRONTEND — Foundation: routing, auth/session, API client (FRONTEND-001, FRONTEND-015)

- **Ngày:** 2026-09-17
- **Branch:** `frontend-foundation-auth-routing` (từ `develop` @ `943e020`)
- **Phạm vi:** `production/frontend` + evidence này. Không đụng `poC/MapEditor` (vẫn dirty như khi bắt đầu), không sửa backend.
- **Commit:** `frontend: align routing auth and api client`

## Đã làm

### FRONTEND-001 — Routing và bảo vệ trang
- Tách shell route ra `App.tsx` (test được độc lập với `ReactDOM`); `main.tsx` chỉ bootstrap.
- **Khôi phục `/catalog`** (trước đây bị comment out trong khi `EventDetailPage` vẫn `navigate('/catalog')` — người dùng rơi vào catch-all). Nav header thêm mục "Sự kiện".
- Route public (`/`, `/catalog`, `/event/:id`, `/auth*`, payment return), buyer (`/account/security`), organizer (`/my-events`, `/create`, `/edit/:id`, `/my-events/:eventId/map`) và admin (`/admin/*`) tường minh; deep-link + refresh giữ nguyên URL (nginx SPA fallback đã có sẵn, không đổi).
- `ProtectedRoute`: khi session đang load chỉ render `LoadingState` — **không flash nội dung đặc quyền**; lỗi session (chưa có phiên xác lập) hiển thị `ErrorState` + retry, không rơi về guest; chưa đăng nhập redirect `/auth?redirect=<path+query+hash>`; thiếu quyền → trang 403 riêng. Permission/role mirror controller BE (`identity.*.global`, `identity.roles.manage.org`, `catalog.events.*`); route admin không có key yêu cầu role `admin`; **không có blanket admin bypass** (BE deny wins).
- `/admin` index điều hướng tới trang đầu tiên user có quyền (không lộ dashboard ẩn); URL lạ → **404 riêng**, không fallback dashboard/home.
- `ErrorBoundary` không leak exception; `RouteErrorBoundary` reset theo route.

### FRONTEND-015 — Đăng nhập và phiên BFF trên SPA
- `AuthProvider` dùng đúng contract BE: `GET /api/v1/session` (credentials include), refresh `POST /api/v1/session/refresh` (CSRF) trước expiry, logout `POST /auth/logout`; **không lưu access/refresh/id token vào bất kỳ web storage nào** (có test cấm).
- Session phải đạt validate shape (`authStrength === 'oidc'`, `expiresAt` parse được, roles/permissions là mảng string) — payload sai/expired → guest, không render đặc quyền.
- **Không còn blanket admin bypass** trong `hasPermission` (bỏ `roles.includes('admin') ⇒ allow all`); UI permission chỉ ẩn/hiện, BE vẫn authoritative.
- Multi-tab logout qua `BroadcastChannel` (chỉ marker, không payload); 401 từ API client → invalidate session; tab focus reload session; logout/network thất bại không báo thành công (`logout(): Promise<boolean>`).
- Lỗi refresh nền tạm thời không hạ phiên đã xác lập; hết hạn → fail closed. Rate-limit 429 hiện banner kèm `retryAfterSeconds` (nếu đọc được header cùng origin).
- `safeLocalPath`: fallback `/` (trước đây `/admin` ép người thường vào console), decode-single, chặn `//`, `\`, control char, double-encode và quay lại `/auth*`.

### API client chuẩn hóa (`apiClient.v2.ts`)
- `VITE_API_BASE_URL` nhận giá trị origin **hoặc** `/api` như docs; normalize bỏ hậu tố `/api`, không tạo `/api/api`; các nơi còn hard-code `http://localhost:5000` đã dùng chung helper.
- `credentials: 'include'` mọi request; CSRF double-submit: đọc `XSRF-TOKEN` (HttpOnly=false), bootstrap `GET /health/live` đúng một lần cho concurrent mutations, báo lỗi rõ nếu không lấy được token; `X-XSRF-TOKEN` cho mọi mutating method.
- Parse thống nhất: success envelope (`data`) + problem+json (`code` số, `correlationId`, `message`) kể cả 2xx sai kiểu (202 problem của BE MFA); 401/403/404/409/429 có message an toàn riêng, `Retry-After` (giây hoặc HTTP-date, ignore giá trị sai); 204/HEAD → undefined; JSON lỗi → lỗi an toàn.
- **Không log secret/token/signature/URL**: không `console.*`, không telemetry; network error → `ApiError(0, message chung)`, abort được giữ nguyên; session 401 phát event cho AuthProvider (trừ `/api/v1/account/*`).
- `apiClient.ts` (v1) chỉ re-export + chuyển `createReservedHold` qua transport chung; `generatedApiClient` xóa client fetch trùng, dùng chung transport.

### Trạng thái dùng chung (FRONTEND-016..024)
- `ErrorState` (alert + retry) mới; dùng lại `LoadingState`/`EmptyState`; `CatalogPage` và các trang admin đã đi qua transport chung nên 401/403/404/409/429 hiển thị nhất quán.

## File đổi

| File | Nội dung chính |
|---|---|
| `src/App.tsx` (mới) | Route tree public/buyer/organizer/admin, guard theo permission/role, 404/403 |
| `src/main.tsx` | Bootstrap mỏng, mount `App` |
| `src/routes.ts` | Route admin gắn `roleName: 'admin'` khi thiếu permissionKey |
| `src/shared/auth.tsx` | AuthProvider BFF: session/refresh/logout/permission, validate shape, multi-tab |
| `src/shared/apiClient.v2.ts` | Transport chuẩn: base URL, CSRF bootstrap, envelope/problem, 401/403/404/409/429 |
| `src/shared/apiTypes.ts` | Thêm `traceId`, `errors` vào `ApiProblemDetails` |
| `src/shared/ProtectedRoute.tsx` | Guard không flash, session-error vs guest, permission/role |
| `src/shared/PermissionGuard.tsx` | Ẩn/hiện khi loading/error/ Chưa xác thực |
| `src/shared/ErrorBoundary.tsx`, `ErrorState.tsx` (mới), `RouteStates.tsx` (mới) | Boundary an toàn, trạng thái lỗi/404/403 dùng chung |
| `src/shared/apiClient.ts`, `generatedApiClient.ts` | Hợp nhất về một transport |
| `src/shared/mapApi.ts`, `catalogUtils.ts`, `realtime/availabilityRealtime.ts` | Dùng `apiBaseUrl`/`apiFetch` chung |
| `src/auth/accountApi.ts` | `safeLocalPath` fallback `/`, sanitize mạnh hơn |
| `src/components/layout/Header.tsx`, `src/layouts/admin/index.tsx` | Logout chỉ điều hướng khi server xác nhận; header account → `/account/security` |
| `src/catalog/CatalogPage.tsx` | Loading/empty/error state dùng chung |
| `src/test/setup.ts` | Clear storage sau mỗi test |
| Tests mới/sửa | `App.test.tsx` (46), `shared/auth.test.tsx` (10), `shared/apiClient.test.ts` (17), `shared/RouteStates.test.tsx` (4), `auth/accountApi.test.ts` (7, cập nhật kỳ vọng) |

## Verification

| Lệnh (trong `production/frontend`) | Kết quả |
|---|---|
| `npm test` | **94/94 pass** (7 file) |
| `npm run typecheck` | pass |
| `npm run build` | pass (vite 5.4.21, ~11.6s) |
| `git diff --check` | sạch (chỉ warning line-ending có sẵn của repo) |

Baseline trước khi sửa cũng pass (17 test cũ giữ nguyên behavior trừ kỳ vọng `safeLocalPath` theo contract mới).

## Gap còn lại / blocker BE (không sửa BE trong lát cắt này)

> **Reconcile 2026-09-17 (backend fix commit `cdd60ee`):** mục 1 (MFA login), 5 (callback hard-code localhost) và 9 (manual JSON envelope/status) đã được backend sửa và regression-tested — xem `docs/reports/2026-09-17-BACKEND-foundation-oidc-routing.md` và evidence runtime ở đó. Mục 8 (`/auth/login` ownership) đã xử lý bằng handoff anonymous authorize → SPA `/auth?redirect=`; nginx FE thêm `location = /auth`. Các mục còn lại (2, 3, 4, 6, 7, 10) không đổi.

1. **Blocker BE (MFA login — reverify tĩnh, khẳng định lại):** `AccountLoginResult` mặc định `UserId = null` (`AccountService.cs:41`); nhánh MFA PostgreSQL chỉ set `ContinueUrl/RequiresMfa/MfaChallengeId` (`:243–247`, nhánh in-memory `:593` cùng lỗi), còn `AccountController.cs:52–60` từ chối `UserId == null` trước nhánh MFA `:63–70`. Response thực tế: HTTP 202 `application/problem+json` code 0 "MFA required." **không `challengeId`** — không phải 401, không phải 202 success DTO dự kiến. FE không thể hoàn tất luồng TOTP từ response này; cần BE truyền `UserId` (hoặc kiểm tra `RequiresMfa` trước). Đối chiếu FE: `accountApi.isMfaChallenge()` + panel MFA đã sẵn sàng, chỉ chờ payload đúng.
   - Exact admin deny (không có role-bypass): `PermissionCache.cs:159–178` chỉ lấy allow từ cùng assignment-scope + user overrides; `AuthorizationDecisionService.cs:51–59` lọc global effects qua `GlobalPermissionOverrides` (mặc định rỗng, `TicketingIdentityOptions.cs:18`) khi có orgId, org effects chỉ cho active member; `:71–76` yêu cầu allow AND no-deny → `hasPermission` FE không blanket-bypass là đúng BE.
   - Session/refresh: PostgreSQL `SessionStore.cs:133–142` loại revoked/expired (`expiresAt <= now`); in-memory `:28–31` không check expiry (fixture, không suy diễn prod). Refresh giữ nguyên `SessionId` (`SessionService.cs:154/208`), guest +6h (`:159`), OIDC `max(expires_in−30,60)` (`:216`), lookup trước refresh (`:144`) — khớp rotation 60s-trước-expiry của FE.
2. **MFA/privileged evidence không có trong session DTO:** admin endpoint yêu cầu `PrivilegedMfa`; session không expose trạng thái MFA nên FE không thể phân biệt 403 thiếu quyền với 403 cần step-up một cách đáng tin.
3. **Permissions chỉ là global effects:** session không có membership org/effective org permission → UI org chỉ ẩn/hiện theo key, không xác nhận được quyền theo org cụ thể (BE vẫn chốt).
4. **Refresh phải xảy ra trước expiry:** PostgreSQL từ chối refresh session đã hết hạn (`SessionStore.cs:133–142`); FE đã xoay sớm 60s nhưng cần smoke staging xác nhận khoảng cách này đủ với `expires_in` thật.
5. **Callback registrations hard-code localhost** (5173/5174/3000) trong `Program.cs:399–422` — deploy khác origin cần seed/config bổ sung; tương tự allowlist `returnUrl` trong `appsettings.json`.
6. **CSRF cross-host không giải được bằng CORS:** XSRF cookie host-only + `SameSite=Lax`; FE phải được serve cùng host với API qua reverse proxy (nginx hiện có) — không chạy FE/API khác host trần trụi.
7. Docs `docs/module-frontend/02-ky-thuat.md` ghi `traceId` trong ví dụ problem; BE thật dùng `correlationId` (FE đã nhận cả hai).
8. **`/auth/login` bị hai bên sở hữu:** backend `AuthController.Login` luôn khởi động BFF OIDC, trong khi `/connect/authorize` khi chưa xác thực cũng challenge về đúng `/auth/login` (`IdentityModuleExtensions.cs:176–184`) → người dùng bị kéo thẳng vào OIDC thay vì trang login React như docs dự kiến. FE đã né bằng cách tự điều hướng SPA `/auth` trước khi gọi API được bảo vệ, và JSON login (`/api/v1/account/login`) chỉ tạo `ticketing_auth` — FE phải đi tiếp OIDC dance qua `startSsoLogin()` mới có `ticketing_session` (đã làm đúng). Cần BE/deploy chốt ownership route `/auth/login` (proxy hoặc handoff) để dòng `challenge → React login` hoạt động không vòng lặp.
9. **Bất nhất envelope khi `ManualJsonFormatting=true`:** nhánh `Content(JsonSerializer.Serialize(...))` ở `SessionController:117–120`, `AdminRoles:176–179` xuất PascalCase và trả 200 bất kể service status. Config mặc định `false` (camelCase) — FE parse lower-case; bật cờ này ở deploy sẽ làm session parse fail-closed thành guest. Chốt một chuẩn envelope trước go-live.
10. **Claim propagation chưa khép kín:** authorize của OpenIddict phát `sub/email/acr/amr` nhưng không có username/DB roles và không tìm thấy `SetDestinations` trong BE — `roles`/`userName` trong session có thể rỗng/lệch token; FE đã tolerate null/[] nhưng xác thực end-to-end thuộc về BE (issuer, MFA destinations, email outbox consumer).
