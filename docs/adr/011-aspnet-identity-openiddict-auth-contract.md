# ADR-011: ASP.NET Identity + OpenIddict authentication contract

**Trạng thái:** Accepted  
**Ngày:** 2026-09-06  
**Thay thế:** Phần Keycloak issuer/provider và phần "browser token handler pending" của [ADR-002](002-bff-authentication.md). Giữ nguyên quyết định không lưu access/refresh token trong Web Storage và mô hình BFF session.

## Context

Identity migration thay Keycloak bằng ASP.NET Core Identity + OpenIddict để có UI đăng ký/đăng nhập/MFA riêng, giảm runtime dependency Keycloak và vẫn giữ chuẩn OAuth/OIDC cho browser BFF lẫn machine clients.

Source hiện tại vẫn dùng Keycloak endpoints trong `AuthController`/`SessionService`, cookie login-state `oidc_login`, cookie BFF `ticketing_session`, bearer JWT validation từ `Jwt:Authority`, RBAC/permission trong Ticketing.Identity và CSRF middleware đang exempt rộng `/auth` + `/api/v1/session`. ADR này chốt contract đích cho các task `IDENTITY-MIG-002..016`; `IDENTITY-MIG-001` không sửa production.

## Decision

Chọn ASP.NET Core Identity cho account credentials/lifecycle và OpenIddict cho authorization server OAuth/OIDC. Browser vẫn đi qua BFF, không nhận access token hoặc refresh token. API vẫn nhận Bearer JWT cho machine/client integration.

### Issuer và endpoint

| Mục | Contract |
|---|---|
| Production issuer | `https://auth.ticketing.<production-domain>` qua cấu hình `AuthServer:Issuer`; phải là HTTPS public URL bất biến, không dùng hostname pod/container. |
| Local issuer | `http://localhost:5000` hoặc origin API local tương ứng; chỉ cho Development. |
| Discovery | `/.well-known/openid-configuration` |
| JWKS | `/.well-known/jwks` |
| Authorization | `/connect/authorize` |
| Token | `/connect/token` |
| Revocation | `/connect/revocation` |
| Logout/end-session | `/connect/logout` |
| BFF callback exact | `/auth/callback` |

`Jwt:Authority` hiện tại được thay bằng `AuthServer:Issuer` qua task sau. Trong dual-provider window dùng scheme riêng `KeycloakBearer` và `OpenIddictBearer`; unknown issuer luôn `401` và không gộp claim từ hai issuer.

### Client và grant

| Client | Loại | Grant được bật | Scope |
|---|---|---|---|
| `ticketing-bff` | confidential first-party | authorization code + refresh token; PKCE bắt buộc S256 | `openid profile email ticketing-api` |
| machine clients | confidential per integration | client credentials | scope nhỏ nhất theo integration |

Không bật implicit grant hoặc resource-owner password grant. `ticketing-bff` client secret chỉ nằm ở backend secret store, không xuất hiện trong frontend, repo, log hoặc report.

### Token và claim

- Access token là JWT ký bất đối xứng do OpenIddict phát hành, validate bằng issuer, audience `ticketing-api`, signature/JWKS, lifetime và `kid`.
- Refresh token lưu server-side trong OpenIddict token store; browser không đọc được.
- Authorization code single-use, PKCE-bound, TTL 5 phút.
- Claim destination allowlist: access token chỉ nhận `sub`, `client_id`/`azp`, scope, `amr`, `acr` và claim vận hành tối thiểu cần cho API. Không phát permission snapshot hoặc PII thừa vào mọi token.
- `sub` trong token user là canonical `public.users.id`/`auth.users.id` UUID. Legacy Keycloak subject giữ ở `external_subject`/`legacy_keycloak_subject` trong giai đoạn chuyển tiếp.
- RBAC/permission nghiệp vụ tiếp tục lấy từ bảng Ticketing.Identity, không từ ASP.NET Identity role hoặc token role claim làm nguồn quyết định cuối.

### Cookie và session

| Cookie | Purpose | Options | Lifetime |
|---|---|---|---|
| `ticketing_auth` | Auth-server login cookie cho `/connect/authorize`, MFA và SSO nội bộ | `HttpOnly=true`, `Secure=true` ở non-development, `SameSite=Lax`, `Path=/` | idle 30 phút customer, 15 phút privileged; absolute 24 giờ customer, 8 giờ privileged |
| `ticketing_session` | Opaque BFF session cookie cho API nghiệp vụ | `HttpOnly=true`, `Secure=true` ở non-development, `SameSite=Lax`, `Path=/` | idle 30 phút customer, 15 phút privileged; absolute 24 giờ customer, 8 giờ privileged |
| `oidc_login` | Login-state/PKCE transient cookie hoặc server-side state key trong migration | `HttpOnly=true`, `Secure=true` ở non-development, `SameSite=Lax`, `Path=/auth` nếu còn dùng cookie | 10 phút |
| `XSRF-TOKEN` | Double-submit CSRF token readable by SPA | `HttpOnly=false`, `Secure=true` ở non-development, `SameSite=Lax`, `Path=/` | rotate on session rotation; expire with session |

Session ID phải rotate sau login, MFA/step-up, role elevation, password reset/change và logout/relogin. Logout xóa `ticketing_session`, `ticketing_auth`, `oidc_login` nếu còn tồn tại và `XSRF-TOKEN`, đồng thời revoke authorization/token liên quan idempotently.

### TTL và lifecycle

| Mục | TTL/chính sách |
|---|---|
| Authorization code | 5 phút, one-time |
| Access token | 10 phút |
| Refresh token | 14 ngày absolute, rotation mỗi lần refresh, reuse detection revoke token family/session |
| Email confirmation token | 24 giờ, single-use |
| Password reset token | 60 phút, single-use/equivalent security-stamp invalidation |
| Pending MFA challenge | 5 phút, opaque, single-use |
| Recovery codes | Trả đúng một lần khi confirm/regenerate, lưu hash theo ASP.NET Identity |
| Step-up window | 10 phút cho refund/export/role grant/admin mutation |
| Lockout | 5 lần sai trong 15 phút, khóa 15 phút; production không tiết lộ account tồn tại |
| Rollback grace window | 7 ngày sau production cutover; Keycloak read-only, không decommission trước `IDENTITY-MIG-016` |

### Account, MFA và error code

- Password migration chọn forced reset. Không import password hash Keycloak và không tạo password giả có thể đăng nhập.
- Register tạo `auth.users` và `public.users` cùng UUID trong transaction; user mới ở trạng thái `pending` đến khi email confirmed. Role mặc định tối đa là `customer`.
- Production yêu cầu confirmed email trước login.
- MFA MVP là TOTP + recovery code bằng ASP.NET Core Identity. Không triển khai WebAuthn/passkey trong migration này.
- `amr`/`acr` chỉ do server tạo từ challenge đã verify; client không được gửi claim để tự nâng auth strength.

| Code | HTTP | Dùng khi |
|---|---:|---|
| `ACCOUNT_ACTION_ACCEPTED` | 202 | Register/resend/forgot trả trung tính, không cho enumeration |
| `ACCOUNT_CONFIRMATION_INVALID` | 400 | Confirm email token sai/hết hạn/replay |
| `PASSWORD_RESET_INVALID` | 400 | Reset token sai/hết hạn/replay hoặc security stamp không khớp |
| `LOGIN_FAILED` | 401 | Credential sai hoặc account không được tiết lộ |
| `ACCOUNT_LOCKED` | 423 | Account bị lockout/tạm khóa khi actor đã được phép biết |
| `ACCOUNT_DISABLED` | 403 | Account disabled/banned khi actor đã được phép biết |
| `MFA_REQUIRED` | 401 | Password đúng nhưng cần MFA challenge |
| `MFA_CHALLENGE_INVALID` | 400 | Challenge/OTP/recovery code sai, hết hạn hoặc replay |
| `STEP_UP_REQUIRED` | 403 | Action đặc quyền cần recent MFA |
| `CSRF_INVALID` | 403 | CSRF missing/mismatch hoặc Origin/Referer không tin cậy |
| `OIDC_REQUEST_INVALID` | 400 | state, PKCE, redirect URI, client, scope hoặc code không hợp lệ |

Public account initiation endpoints phải trả response trung tính khi có thể để chống account enumeration.

### CSRF, CORS và redirect

Không exempt rộng `/auth*` hoặc `/api/v1/session*` cho state-changing request. Chỉ exempt có chủ đích cho protocol callback/backchannel không thể mang double-submit token, ví dụ `/auth/callback` và OpenIddict protocol endpoints cần thiết. Register, login credential POST, logout, reset/change password và MFA mutation phải kiểm Origin/Referer + `X-XSRF-TOKEN` khớp cookie `XSRF-TOKEN`.

Return/continue URL chỉ chấp nhận relative URL hoặc allowlist origin/path đã cấu hình. Redirect URI OAuth phải exact-match với registered URI.

### Rollback

Rollback dùng provider routing/feature flag: `Keycloak`, `Dual`, `OpenIddict`. Không rollback bằng cách drop schema `auth`, xóa user, xóa audit hoặc copy password ngược sang Keycloak. Keycloak giữ read-only trong 7 ngày sau cutover; chỉ task `IDENTITY-MIG-016` được thu hồi secret, xóa adapter/runtime dependency và decommission.

## Consequences

- Các task sau phải dùng `AuthServer:*` làm contract chung và cập nhật OpenAPI/config/docs khi đổi behavior.
- `IDENTITY-MIG-002` tạo `AuthDbContext` schema `auth` và đổi tên `Ticketing.Identity.IdentityOptions` để tránh xung đột với framework.
- `IDENTITY-MIG-003` trở đi phải fail startup ở production nếu thiếu HTTPS issuer, signing/encryption key, persistent shared Data Protection key store hoặc exact redirect URI.
- `IDENTITY-MIG-010` phải thu hẹp CSRF exemption hiện tại.

## Rejected alternatives

- Giữ Keycloak làm issuer lâu dài: không đạt mục tiêu bỏ UI/runtime dependency Keycloak.
- SPA nhận access/refresh token trực tiếp: tăng blast radius XSS và trái ADR-002 phần còn hiệu lực.
- Import password hash Keycloak: không bảo đảm tương thích/an toàn và tăng rủi ro credential handling.
- WebAuthn/passkey trong migration MVP: cần threat model/thư viện riêng, để sau TOTP.
- Tự viết OAuth/JWT/JWKS/TOTP: rejected; dùng ASP.NET Identity/OpenIddict.

## Validation

ADR này hoàn thành khi mọi lựa chọn A/B về issuer, grant, cookie, TTL, user mapping, MFA MVP và rollback window đã được chốt trong tài liệu migration. Runtime validation thuộc các task `IDENTITY-MIG-002..016`.
