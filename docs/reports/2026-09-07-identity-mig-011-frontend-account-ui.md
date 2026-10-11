# Bàn giao IDENTITY-MIG-011 — Frontend custom account UI

- Ngày: 2026-09-07
- Branch: `identity-mig-011-frontend-account-ui`
- Commit base/head: `cfb8d2f` (develop) → commit `feat(identity): add custom account frontend` trên branch này
- Trạng thái: DONE

## Contract và quyết định

- Trước: `/auth` là trang "bấm nút chuyển sang Keycloak/OIDC server", không có form đăng nhập/đăng ký nào; mọi mutation phía frontend dùng fetch trần (không đủ CSRF); logout/refresh POST không gửi `X-XSRF-TOKEN` → vi phạm contract CSRF MIG-010; UI còn hiển thị chữ "Keycloak".
- Sau:
  - UI account đầy đủ: login + MFA step, register, confirm-email, resend-confirmation, forgot/reset password, MFA setup/confirm/recovery-codes, disable/regenerate có step-up, change password — không hiển thị Keycloak ở bất kỳ đâu.
  - Toàn bộ mutation account đi qua `apiFetch` (credentials: 'include' + `X-XSRF-TOKEN` double-submit + `X-Correlation-ID`); browser chỉ giữ opaque cookie (`ticketing_session`, `ticketing_auth`, `oidc_login`, `XSRF-TOKEN`) — không đọc/lưu access/refresh/id token.
  - Login: POST `/api/v1/account/login` → 200 (cookie `ticketing_auth`) → full navigation `GET {api}/auth/login?returnUrl=<SPA>` để hoàn tất OIDC dance và nhận `ticketing_session` (xác minh từ `AuthController`/`OpenIddictController`: không tồn tại trang login server-render; authorize challenge vào `/auth/login` sẽ loop nếu chưa có auth cookie). 202 `mfaRequired` → nhập TOTP/recovery qua `/account/login/mfa` rồi mới SSO.
  - Flow pages nhận token qua query: `/auth/confirm-email?userId=&token=`, `/auth/reset-password?userId=&token=`. Backend chưa có email-sender/consumer nào dựng link (chỉ ghi outbox) nên đây là contract frontend mới, sẽ được email template tiêu thụ sau (xem rủi ro).
  - Trang `POST /auth/logout`, `POST /api/v1/session/refresh` giờ gửi CSRF header (trước đó thiếu → bị chặn bởi MIG-010).
  - Step-up: backend báo MFA-required bằng `403 problem code 1003` (policy deny không detail; endpoint MFA cá nhân kèm detail "MFA verification required."). Session payload không lộ bằng chứng mạnh nên UI thực hiện reactive: gọi thao tác đặc quyền → gặp 403/1003 → lưu pending action (chỉ tên action, không phải credential) vào sessionStorage → đăng xuất → đăng nhập lại bằng MFA → tự chạy lại thao tác khi quay lại `/account/security`.
  - Thiết lập MFA hiển thị `sharedKey` + `authenticatorUri` dạng text (không thêm thư viện QR — xem rủi ro).
- Security/data boundary: token xác nhận/đặt lại mật khẩu chỉ nằm trên URL query, không đưa vào log/telemetry/state; recovery code hiển thị đúng một lần.
- Quyết định không làm: WebAuthn/passkey, social login (ngoài phạm vi card); QR render bằng thư viện mới; E2E browser (chưa có hạ tầng Playwright trong repo — acceptance ghi "nếu hạ tầng test có sẵn").

## Dependency đã xác minh

- Contract 005–010 đã merge trên develop (`cfb8d2f` + các commit trước): endpoints account/MFA/session, CSRF cookie+header, cookie flags, error codes.
- Runtime: dev = SPA 5173 ↔ API 5000 (cross-origin, same-site localhost; cookie localhost chia sẻ giữa port nên double-submit JS đọc được); prod = nginx single-origin. CORS "Frontend" đã allow credentials + headers.

## File đã đổi (production/frontend)

| File | Thay đổi | Lý do |
|---|---|---|
| `src/shared/apiTypes.ts` | thêm | Tách `ApiError`/`ApiProblemDetails` (bổ sung `message`, `code` số) để shared/auth và API client import không cycle |
| `src/shared/apiClient.v2.ts` | export `apiBaseUrl`; import type từ apiTypes | accountApi cần base URL để build SSO URL |
| `src/shared/auth.tsx` | logout/refresh chuyển qua `apiFetch` (CSRF); `login()` trỏ về SPA `/auth`; bỏ chữ Keycloak trong luồng | Khớp contract MIG-010; custom UI là entry |
| `src/shared/ProtectedRoute.tsx` | hỗ trợ `children`, comment bỏ Keycloak | Cho phép bọc `/account/security` |
| `src/auth/accountApi.ts` | thêm | Typed client account/session: register…MFA, `safeLocalPath`, `ssoReturnUrl/LoginUrl`, step-up helpers, pending action |
| `src/auth/AuthForm.tsx` | thêm | Primitives form: `AuthField`, `AuthAlert`, `AuthSubmitButton`, `useCountdown`, password policy hint |
| `src/auth/AuthLoginPanel.tsx` | viết lại | Form email/password + bước MFA 202; lỗi trung tính, cooldown 429, autocomplete, field error + focus |
| `src/auth/AuthRegisterPanel.tsx` | thêm | Register + điều khoản, trạng thái "kiểm tra email" trung tính |
| `src/auth/AuthPage.tsx` | viết lại | Tabs login/register, trạng thái loading/authenticated, giữ `?redirect=` |
| `src/auth/AccountFlows.tsx` | thêm | ConfirmEmailPage, ResendConfirmationPage, ForgotPasswordPage, ResetPasswordPage |
| `src/auth/AccountSecurityPage.tsx` | thêm | Đổi mật khẩu (revoke session), MFA wizard setup→confirm→recovery một lần, disable/regenerate + step-up |
| `src/auth/AuthBrandPanel.tsx` | bỏ "Keycloak + PKCE" | Kết quả card: không hiển thị Keycloak |
| `src/auth/AuthDevAccounts.tsx` | xóa | Tài khoản dev Keycloak cũ, không còn dùng |
| `src/auth/auth.css` | thêm ~400 dòng | Styles form/alert/field/spinner/recovery/security page |
| `src/main.tsx` | thêm 6 route | `/auth/confirm-email|resend-confirmation|forgot-password|reset-password`, `/account/security` |
| `package.json` + lock | devDeps vitest/testing-library; scripts `test` | Component/integration test hạ tầng |
| `vitest.config.ts`, `src/test/setup.ts` | thêm | Vitest jsdom setup |
| `src/auth/accountApi.test.ts`, `AuthPages.test.tsx`, `AccountSecurityPage.test.tsx` | thêm | 17 tests |

## Migration/SQL

- Không có (frontend thuần). Không chạm backend.

## Test evidence

```text
# production/frontend
> npm run typecheck        → tsc --noEmit: 0 lỗi
> npm test                 → vitest run: 3 files / 17 tests passed
     accountApi.test.ts         7 (CSRF header, envelope unwrap, 202 MFA, problem code 2011,
                                 429 Retry-After, redirect guard, Web Storage không có token)
     AuthPages.test.tsx         7 (login error trung tính, SSO sau login, MFA 202→code→SSO,
                                 MFA sai → quay lại credentials, register validation/focus/success/neutral)
     AccountSecurityPage.test.tsx 3 (403+1003 → step-up + pending action, pending auto re-run,
                                 setup→confirm→recovery codes một lần)
> npm run build            → tsc && vite build: ✓ built in 22.85s
> npx eslint <các file đổi> → 0 lỗi  (full-repo lint còn 1 lỗi PRE-EXISTING ở
  src/createEvent/StepBasicInfo.tsx:89 — file không nằm trong diff của task)
```

## Negative evidence

- Case: login sai mật khẩu / email chưa confirm / bị lockout → server 401 code 2011; UI hiển thị thông báo chung, không phân biệt enumeration (test: AuthPages.test).
- Case: MFA code sai → challenge một lần bị tiêu hao; UI tự quay về bước nhập mật khẩu để tạo challenge mới (test).
- Case: gọi disable/regenerate MFA với phiên yếu → 403 code 1003 → step-up, không để lộ lỗi nội bộ (test).
- Case: CSRF missing/mismatch không test trực tiếp UI (middleware đã có backend test); client test xác nhận header được gửi bằng giá trị cookie hiện có.
- Không log/telemetry secret: token confirm/reset chỉ nằm trong URL & state local; không đưa vào telemetry stub.

## Observability

- Không có log mới phía frontend ngoài telemetry stub có sẵn; không có secret trong log.

## Rủi ro còn lại

1. Backend chưa có email consumer dựng link confirm/reset (outbox chỉ ghi `identity.email_confirmation_requested`/`password_reset_requested`) — link phải trỏ `/auth/confirm-email|reset-password?...` theo contract mới; cần nối khi làm Notification/email (gợi ý task sau hoặc MIG-012 forced-reset).
2. Không có endpoint trạng thái MFA (vd GET `/account/mfa`), nên UI không biết account đã bật TOTP hay chưa; các nút disable/regenerate dựa vào 403 reactive + step-up. Nên bổ sung endpoint trạng thái (backend, ngoài ownership task này) để cải thiện UX.
3. Không render QR (không thêm dependency); người dùng nhập secret thủ công qua `sharedKey`/`authenticatorUri`. Thêm thư viện QR nhỏ khi cần.
4. E2E register→confirm→login và login→MFA→admin chưa chạy: repo chưa có Playwright/hạ tầng browser test; chỉ có component/integration (jsdom) + backend WAF test từng mảnh. Gợi ý đưa vào gate MIG-014.
5. Redirect_uri của client `ticketing-bff` seed cứng `5173/5174` (backend) — khi chạy qua nginx origin khác cần đăng ký thêm (điểm đã ghi trong report MIG-008/010).

## Rollback

1. Revert commit trên develop (branch này chỉ sửa frontend + devDeps test; không có migration DB).
2. UI trở về trạng thái pre-MIG-011; logout/refresh không gửi CSRF → chờ backend/khách hàng BFF cũ — lưu ý: MIG-010 backend vẫn chặn mutation thiếu header nên cần giữ phần shared/auth fix (đây là điểm bắt buộc của task, không phải rollback option).

## Task kế tiếp

- IDENTITY-MIG-012 — Import user Keycloak + forced-reset: đã ready (dependency 002/005/006 đã merge). Có thể dùng contract link `/auth/reset-password?...` cho email forced-reset khi tích hợp.
