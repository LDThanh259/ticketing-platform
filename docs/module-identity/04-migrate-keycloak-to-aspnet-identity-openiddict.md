# Migration Keycloak sang ASP.NET Core Identity + OpenIddict

Tài liệu thực thi liên quan:

- [Work packages giao cho agent](05-migration-work-packages.md)
- [Runbook deploy/cutover/rollback](06-migration-deployment-runbook.md)
- [Prompt và mẫu bàn giao agent](07-migration-agent-prompts-and-handoff.md)

## 1. Mục tiêu và quyết định kiến trúc

Tài liệu này mô tả kế hoạch thay Keycloak bằng hai thành phần chạy trong hệ thống .NET:

- **ASP.NET Core Identity**: user, password hash, lockout, email verification, reset password, external login và MFA credential.
- **OpenIddict**: OAuth 2.0/OpenID Connect server, authorization code + PKCE, access/refresh token, discovery, JWKS, signing-key rotation và token validation.

Ticketing.Identity vẫn giữ session BFF, RBAC/permission theo organization, audit và các policy nghiệp vụ. Migration không chuyển RBAC sang OpenIddict.

Mục tiêu chính là cho phép frontend dùng UI riêng của sản phẩm bán vé mà không phụ thuộc giao diện Keycloak, nhưng vẫn giữ chuẩn OIDC/OAuth và cơ chế bearer JWT cho API client.

Contract đích đã được chốt tại [ADR-011: ASP.NET Identity + OpenIddict authentication contract](../adr/011-aspnet-identity-openiddict-auth-contract.md). Nếu có mâu thuẫn, ADR-011 là nguồn quyết định cho issuer, endpoint, grant, cookie, TTL, user mapping, MFA MVP, error code và rollback window.

## 2. Phạm vi không làm

- Không tự viết JWT format, JWKS endpoint hoặc OAuth protocol.
- Không lưu password plaintext; password chỉ lưu dưới dạng hash do ASP.NET Core Identity quản lý.
- Không đưa access token/refresh token vào localStorage hoặc sessionStorage.
- Không thay thế authorization nghiệp vụ bằng role claim trong token.
- Không xóa Keycloak trước khi cutover và rollback gate hoàn tất.

## 3. Kiến trúc đích

```text
React custom UI
  ├─ /register, /login, /forgot-password, /mfa
  └─ authorization code + PKCE
          │
          ▼
Ticketing.Api
  ├─ ASP.NET Core Identity: account + credentials
  ├─ OpenIddict server: authorize/token/revoke/discovery/JWKS
  ├─ SessionService: opaque ticketing_session (BFF)
  └─ Ticketing.Identity: RBAC, permission, org scope, audit
          │
          ▼
      PostgreSQL
```

Browser vẫn dùng `ticketing_session`. Machine client vẫn có thể dùng `Authorization: Bearer <access_token>`. OpenIddict thay Keycloak ở vai trò issuer và authorization server; SessionService không cần expose token cho browser.

### 3.1 Quyết định luồng browser

Giữ nguyên mô hình BFF/OIDC hiện tại để giảm phạm vi cutover:

```text
/auth/login
  → /connect/authorize (OpenIddict)
  → chưa có auth-server cookie: chuyển tới React /login
  → React POST credential tới account API
  → ASP.NET Identity xác thực và tạo auth-server cookie HttpOnly
  → tiếp tục /connect/authorize
  → /auth/callback?code&state
  → backend đổi code lấy token
  → tạo ticketing_session
```

Có hai cookie với trách nhiệm khác nhau:

| Cookie | Phạm vi | Mục đích |
|---|---|---|
| auth-server cookie | `Path=/`, scheme riêng | Phiên đăng nhập của authorization server, phục vụ SSO/authorize/MFA |
| `ticketing_session` | `/` | Phiên BFF của ứng dụng; browser dùng cookie này khi gọi API nghiệp vụ |

Không dùng token proprietary của `MapIdentityApi` làm access token hệ thống. Nếu dùng các endpoint helper của ASP.NET Core Identity thì chỉ tái sử dụng account lifecycle; token OAuth/OIDC phải do OpenIddict phát hành.

### 3.2 Luồng machine client

Machine-to-machine dùng client credentials với client secret/certificate riêng. User-facing client chỉ dùng authorization code + PKCE; không bật resource-owner password grant.

Đăng ký ít nhất hai OpenIddict application tách biệt:

| Client | Loại | Grant | Redirect/scope |
|---|---|---|---|
| `ticketing-bff` | confidential first-party | authorization code + refresh token + PKCE | chính xác `/auth/callback`; `openid profile email ticketing-api` |
| từng machine integration | confidential | client credentials | không redirect URI; scope nhỏ nhất cần thiết |

Client secret của `ticketing-bff` chỉ tồn tại ở backend secret store. Không dùng lại tên/secret `ticketing-spa` nếu client thực tế là confidential BFF.

### 3.3 Contract chốt bởi IDENTITY-MIG-001

| Mục | Giá trị |
|---|---|
| Production issuer | `https://auth.ticketing.<production-domain>` qua `AuthServer:Issuer`; HTTPS public bất biến |
| Local issuer | `http://localhost:5000` hoặc origin API local tương ứng; Development only |
| Discovery/JWKS | `/.well-known/openid-configuration`, `/.well-known/jwks` |
| Protocol endpoints | `/connect/authorize`, `/connect/token`, `/connect/revocation`, `/connect/logout` |
| Client BFF | `ticketing-bff`, confidential, authorization code + refresh token, PKCE S256 bắt buộc |
| Machine clients | confidential per integration, client credentials only, least-privilege scope |
| Audience | `ticketing-api` |
| Token format | access token JWT ký bất đối xứng qua OpenIddict; refresh token server-side |
| Canonical user ID | `public.users.id = auth.users.id = sub` UUID; legacy Keycloak subject giữ riêng |
| Cookie | `ticketing_auth`, `ticketing_session`, transient `oidc_login`, `XSRF-TOKEN` |
| TTL | auth code 5 phút; access token 10 phút; refresh token 14 ngày; login state/MFA challenge 5-10 phút theo ADR |
| Password migration | forced reset; không import password hash Keycloak |
| MFA MVP | TOTP + recovery code; WebAuthn/passkey ngoài phạm vi migration này |
| Rollback | provider mode `Keycloak`/`Dual`/`OpenIddict`; grace window 7 ngày sau cutover |

Chi tiết cookie options, step-up window, lockout, error code và CSRF exemption nằm trong ADR-011.

## 4. Mapping thành phần hiện tại

| Hiện tại | Sau migration | Ghi chú |
|---|---|---|
| Keycloak user/password | `AspNetUsers` + ASP.NET Core Identity | Bắt buộc hash password bằng hasher chuẩn; không copy password từ Keycloak |
| Keycloak `sub` | `AspNetUsers.Id` hoặc `LegacyExternalSubject` | Giữ cột legacy để mapping trong giai đoạn chuyển tiếp |
| Keycloak `roles` | Bảng RBAC hiện có của Ticketing.Identity | Token chỉ chứa claim tối thiểu cần cho client/API |
| Keycloak `acr/amr` | OpenIddict claims từ authentication/MFA server | `PrivilegedMfa` vẫn kiểm tra bằng chứng server đã xác thực |
| Keycloak authorization code | OpenIddict authorization endpoint | Frontend dùng custom UI + PKCE |
| Keycloak JWKS | OpenIddict discovery/JWKS | Phải có key persistence và rotation |
| Keycloak refresh/revoke | OpenIddict token store + SessionService | Revoke phải idempotent |
| `oidc_login` cookie | Giữ state/PKCE cookie hoặc server-side state store | Không dùng để lưu password/token |
| `ticketing_session` | Giữ nguyên | Không đổi contract frontend nếu có thể |

## 5. Thiết kế dữ liệu

### 5.1 Identity schema và DbContext

Không đặt tên context mới là `IdentityDbContext` vì repo đã có lớp cùng tên. Tạo `AuthDbContext : Microsoft.AspNetCore.Identity.EntityFrameworkCore.IdentityDbContext<ApplicationUser, ApplicationRole, Guid>` và đặt các bảng credential trong PostgreSQL schema `auth` để không đụng bảng nghiệp vụ `public.users`:

```text
auth.users
auth.roles
auth.user_roles
auth.user_claims
auth.user_logins
auth.user_tokens
```

OpenIddict lưu các bảng token/authorization/application riêng (tên bảng phải được chốt trong migration, không dùng `EnsureCreated`):

```text
auth.openiddict_applications
auth.openiddict_authorizations
auth.openiddict_scopes
auth.openiddict_tokens
```

Không dùng role của ASP.NET Identity làm nguồn authorization nghiệp vụ. Nếu `auth.roles` được giữ để framework hoạt động, bảng này không thay thế các bảng role/permission hiện tại của Ticketing.Identity.

Repo trước MIG-002 có `Ticketing.Identity.IdentityOptions`, trùng tên với `Microsoft.AspNetCore.Identity.IdentityOptions`. Khi triển khai phải đổi tên options hiện tại thành `TicketingIdentityOptions` hoặc luôn dùng namespace đầy đủ; ưu tiên đổi tên để tránh bind/config nhầm.

### 5.2 Liên kết user local

User nghiệp vụ hiện tại phải tiếp tục giữ ID ổn định để không làm mất role, permission, organization membership, audit và ownership dữ liệu.

Quyết định mapping:

```text
public.users.id                    = canonical business user id, không đổi
auth.users.id                      = cùng UUID với public.users.id
public.users.external_subject      = legacy Keycloak subject, nullable sau cutover
auth.users.legacy_keycloak_subject = subject cũ, unique khi khác null
```

Dùng cùng UUID tránh thêm một lớp mapping cho mọi request và giữ nguyên foreign key/ownership hiện tại. Việc tạo hai bản ghi phải nằm trong cùng transaction hoặc qua outbox/inbox idempotent nếu tách context. Không dùng email làm khóa định danh lâu dài. Email chỉ dùng để reconcile có kiểm soát, phải normalize và xử lý duplicate trước khi import.

### 5.3 Password migration

Không thể chuyển password hash Keycloak sang ASP.NET Identity một cách tổng quát nếu không có format/secret tương thích. Chọn một trong hai chiến lược:

1. **Forced reset**: import user/profile/role, đánh dấu `PasswordResetRequired=true`, gửi email đặt password mới.
2. **Lazy migration**: giữ Keycloak read-only trong thời gian ngắn; khi user login lần đầu, xác thực ở Keycloak rồi yêu cầu đặt password local và chuyển user.

Khuyến nghị cho trạng thái repo hiện tại: **forced reset**. Lazy migration cần giữ Keycloak online, xử lý credential bridge và làm rollback phức tạp hơn; chỉ chọn khi đã có lượng user production lớn và đo được forced reset không chấp nhận được.

Quy trình forced reset:

1. Export Keycloak user ID, username, normalized email, email-verified, enabled và created-at.
2. Từ chối cutover nếu email duplicate/invalid hoặc không map duy nhất tới `public.users`.
3. Tạo `auth.users` với cùng UUID, không đặt password có thể đăng nhập.
4. Phát reset token riêng cho user, gửi email qua Notification/outbox; response không tiết lộ email tồn tại hay không.
5. Khi đặt password thành công, cập nhật security stamp, revoke mọi legacy session và audit sự kiện.

## 6. Luồng đăng ký, đăng nhập và MFA với UI riêng

### Đăng ký

```text
POST /api/v1/account/register
  → validate email/password/terms
  → transaction tạo auth.users + public.users cùng UUID
  → Identity user chưa được phép đăng nhập
  → gửi verification token
  → user click link
  → EmailConfirmed=true và public.users.status=active
```

Không cấp role đặc quyền lúc đăng ký. User mới nhận role `customer` hoặc không có role tùy policy sản phẩm.

Contract tối thiểu:

| Endpoint | Request | Kết quả công khai |
|---|---|---|
| `POST /api/v1/account/register` | email, password, displayName, termsVersion | luôn trả thông báo trung tính; không lộ email đã tồn tại |
| `GET /api/v1/account/confirm-email` | userId, code | xác nhận một lần; link hết hạn trả lỗi chung |
| `POST /api/v1/account/resend-confirmation` | email | luôn trả `202` trung tính |
| `POST /api/v1/account/forgot-password` | email | luôn trả `202` trung tính |
| `POST /api/v1/account/reset-password` | email, code, newPassword | reset một lần, revoke session/security stamp |

### Login OIDC

`/auth/login` tiếp tục là BFF kickoff: tạo `state` + PKCE và redirect tới `/connect/authorize`. Nếu thiếu auth-server cookie, backend chuyển sang React tại `Frontend:BaseUrl` + `/auth?redirect=<SPA destination>`; đích lấy từ `oidc_login` đã bảo vệ và khớp state (thiếu/sai thì `/`), không chuyển authorize URL vào React. React hiện tại gửi credential/MFA đến account API rồi gọi lại `/auth/login` để bắt đầu OIDC mới; không resume `continueUrl` cũ. Sau đó OpenIddict phát code và `/auth/callback` tạo `ticketing_session`. `/auth` thuộc SPA; `/auth/login`, `/auth/callback`, `/auth/logout` thuộc backend.

Không cho frontend tùy ý gửi `continueUrl`: server phải ký/bảo vệ state và chỉ cho URL tương đối hoặc allowlist hiện có.

### MFA

MVP dùng **TOTP + recovery code** do ASP.NET Core Identity hỗ trợ trên .NET 10. WebAuthn/passkey không được coi là có sẵn trong stack hiện tại; triển khai sau bằng thư viện/phiên bản framework đã đánh giá và threat model riêng.

Login password hợp lệ nhưng user bật 2FA trả mã nghiệp vụ `MFA_REQUIRED` cùng challenge opaque có TTL ngắn. Client gửi TOTP hoặc recovery code tới endpoint verify; chỉ sau khi server xác minh mới tạo auth-server cookie. Authentication server đưa `amr=["pwd","otp"]` và `acr` đã chuẩn hóa vào principal/token. Policy `PrivilegedMfa` tiếp tục fail-closed khi thiếu bằng chứng.

Endpoint MFA tối thiểu:

| Endpoint | Yêu cầu |
|---|---|
| `POST /api/v1/account/mfa/setup` | authenticated; trả shared key/otpauth URI một lần, chưa enable |
| `POST /api/v1/account/mfa/confirm` | TOTP hợp lệ; enable 2FA, trả recovery codes một lần |
| `POST /api/v1/account/mfa/verify` | pending challenge + TOTP/recovery code; rate limit chặt |
| `POST /api/v1/account/mfa/regenerate-recovery` | recent strong authentication |
| `POST /api/v1/account/mfa/disable` | recent strong authentication; audit bắt buộc |

Không tin `acr/amr` do request client tự gửi. Claim phải được tạo từ kết quả challenge MFA đã kiểm tra server-side.

## 7. Các thay đổi code dự kiến

### Backend

- Thêm package ASP.NET Core Identity và OpenIddict phiên bản tương thích .NET hiện tại.
- Tạo `ApplicationUser`/`ApplicationRole`/`AuthDbContext` và migration riêng trong schema `auth`.
- Thêm `AccountController`/minimal endpoints cho register, verify email, login, logout, forgot/reset password, change password.
- Thay `AuthController.Login/Callback` để dùng OpenIddict discovery/authorize endpoint.
- Thay `JwtOptions.Authority` bằng issuer nội bộ; giữ `Jwt:Audience` cho API.
- Cấu hình `AddOpenIddict().AddServer()`, validation và ASP.NET Core integration.
- Chỉ bật authorization-code + refresh-token cho user client và client-credentials cho machine client; bắt buộc PKCE cho authorization-code.
- Khai báo endpoint permission, grant permission, response type và scope permission cho từng OpenIddict application.
- Khai báo claim destination rõ ràng; access token chỉ chứa `sub`, client/scopes và claim thực sự cần. Không tự động đưa PII/permission snapshot vào mọi token.
- Chọn access token JWT ký bất đối xứng để giữ tương thích bearer/JWKS hiện tại; không dùng token proprietary của ASP.NET Identity.
- Persist signing/encryption certificates; không dùng development certificate ở staging/production.
- Bổ sung key rotation với `kid`, overlap thời gian và JWKS cache.
- Giữ `SessionAuthenticationMiddleware`, `SessionStore`, `SessionService`, CSRF và RBAC.
- Thay các chỗ kiểm tra `AuthStrength == "oidc"` bằng giá trị/provider-neutral (`authenticated`, `password`, `mfa`, hoặc enum tương đương).
- Bảo đảm các policy `Customer`/`Organizer`/`Admin` hiện dùng `RequireRole` vẫn nhận role từ nguồn DB đáng tin cậy, hoặc chuyển chúng sang `AuthorizationDecisionService` trước cutover.
- Xóa các HTTP call và endpoint phụ thuộc đường dẫn Keycloak sau cutover.

### Frontend

- Thêm trang login/register/verify-email/forgot-password/reset-password.
- Thêm trang MFA enrollment/challenge và recovery code.
- Giữ `credentials: 'include'`; không lưu token vào Web Storage.
- Giữ `X-XSRF-TOKEN` cho mọi mutation không exempt.
- Hiển thị lỗi `401/403` và hướng dẫn step-up MFA rõ ràng.

## 8. Chiến lược migration theo giai đoạn

### Phase 0 — Chuẩn hóa contract

- Chốt canonical user ID và mapping `identity_user_id`.
- Chốt issuer, audience, scopes, claim names và MFA evidence.
- Liệt kê toàn bộ service/client đang tin Keycloak issuer/JWKS.
- Export danh sách user, email verified, status, roles, organization membership và audit reference.
- Chốt hostname issuer production bất biến; không dùng hostname pod/container làm issuer.
- Chốt TTL authorization code, access token, refresh token, auth-server cookie và `ticketing_session`.
- Chốt chính sách account enumeration, password, lockout, email token và MFA recovery.

### Phase 1 — Dual-read, chưa đổi issuer

- Tạo schema ASP.NET Identity/OpenIddict.
- Seed application/client/scope.
- Import user/profile/role mapping, không import password nếu không chắc format.
- Thêm feature flag cho authentication provider.
- Backend vẫn chấp nhận Keycloak token; chưa phát token OpenIddict cho production.
- Dùng hai authentication scheme/issuer được đặt tên rõ ràng; không gộp claims từ hai principal vào cùng identity.
- Data Protection key ring và OpenIddict signing/encryption key phải dùng chung giữa mọi replica.

### Phase 2 — Custom UI và shadow validation

- Deploy UI register/login/MFA ở môi trường staging.
- OpenIddict phát token trên hostname/issuer staging.
- Chạy song song contract tests, JWT validation, session creation, RBAC, MFA và CSRF.
- Kiểm tra logout/revoke/refresh trên nhiều replica.

### Phase 3 — Canary

- Chọn nhóm user nội bộ/nhỏ.
- Route login mới theo feature flag.
- Theo dõi login success, callback error, refresh failure, 401/403, reset-password và MFA failure.
- Không migrate role/permission bằng token; đối chiếu với DB Ticketing.

### Phase 4 — Cutover

- Freeze thay đổi identity mapping.
- Chạy final reconciliation user/email/roles/membership.
- Buộc user reset password hoặc hoàn tất lazy migration.
- Chuyển issuer API client sang OpenIddict.
- Xóa/rotate Keycloak client secret khỏi production secret store.
- Giữ Keycloak read-only trong thời gian rollback window.
- Không chấp nhận token mới từ issuer Keycloak sau deadline; token cũ chỉ được chấp nhận trong grace window đã chốt.

### Phase 5 — Decommission

- Thu hồi client/secret Keycloak.
- Xóa adapter Keycloak sau khi hết session/token legacy.
- Giữ legacy subject và audit mapping theo retention policy.
- Cập nhật runbook, incident response và disaster recovery.

## 9. Rollback

Rollback phải là chuyển feature flag/issuer routing, không rollback bằng cách xóa migration hoặc xóa user.

Điều kiện rollback:

- Tỷ lệ login/refresh lỗi vượt threshold đã chốt.
- JWKS/signing key không được các client lấy ổn định.
- Sai mapping user dẫn đến sai role/ownership.
- MFA privileged endpoint cho phép hoặc từ chối sai.

Trước khi cutover phải chứng minh:

- Keycloak client vẫn còn hoạt động trong rollback window.
- User mapping hai chiều không tạo duplicate.
- Session cũ được revoke hoặc hết hạn theo kế hoạch.

## 10. Security và vận hành bắt buộc

- HTTPS bắt buộc; không disable transport security ở production.
- Signing/encryption certificate lưu secret manager/HSM phù hợp, có backup và rotation.
- Không log password, reset token, OTP, recovery code, access token hoặc refresh token.
- Rate limit register, login, reset password, MFA challenge và callback.
- Email verification token dùng một lần, TTL ngắn, hash khi lưu.
- Refresh token rotation và reuse detection.
- Giữ OpenIddict token/authorization storage. Nếu yêu cầu revoke access token ngay lập tức, bật token-entry validation cho API cùng database và đo chi phí query.
- Authorization code phải one-time, TTL ngắn và bắt buộc PKCE; không bật implicit/password grant.
- Account cookie và `ticketing_session` phải khác tên/scheme; logout xóa cả hai và revoke OpenIddict authorization/token liên quan.
- CORS chỉ cho phép frontend origin đã định nghĩa.
- Cookie `ticketing_session`, auth-server cookie và `XSRF-TOKEN` đặt `Path=/`, HttpOnly/Secure/SameSite phù hợp.
- Sửa CSRF exemption hiện tại: không miễn toàn bộ `/auth*`. Chỉ callback/authorize protocol cần exemption có chủ đích; register, login credential, logout, reset password và MFA mutation phải kiểm tra Origin/Referer + CSRF token.
- Data Protection key ring phải persist ngoài container, mã hóa at rest và dùng chung giữa replica; mất key không được làm mọi session/reset token vô hiệu ngoài kế hoạch.
- Audit register, email verification, password change, MFA enrollment/reset, login failure, revoke session và admin action.
- Job dọn authorization code/token hết hạn và metric dung lượng bảng OpenIddict.

### 10.1 Cấu hình bắt buộc

```text
AuthServer:Issuer
AuthServer:SigningCertificate
AuthServer:EncryptionCertificate
AuthServer:AccessTokenMinutes=10
AuthServer:RefreshTokenDays=14
AuthServer:AuthorizationCodeMinutes=5
AuthServer:CookieMinutes=30
AuthServer:AllowedRedirectUris
Identity:RequireConfirmedEmail
Identity:Password:*
Identity:Lockout:*
Identity:Mfa:*
DataProtection:KeyPath/KeyStore
```

Secret/certificate không ghi vào `appsettings.json` hoặc image. Startup phải fail-closed khi production thiếu issuer HTTPS, signing key, encryption key, shared Data Protection store hoặc redirect URI hợp lệ.

## 11. Acceptance checklist

- User đăng ký bằng UI riêng và nhận email verification.
- User chưa verify email không đăng nhập được nếu policy yêu cầu.
- Password hash không thể đọc ngược; không còn password Keycloak trong app DB.
- Duplicate email/case-variant không tạo hai business user; register song song chỉ tạo một account.
- Register/forgot/resend trả response trung tính, không cho dò tài khoản.
- Login tạo đúng `ticketing_session`, không trả token cho browser.
- Bearer JWT issuer/audience/signature/expiry được validate bằng OpenIddict JWKS.
- Refresh token rotation, revoke và reuse detection hoạt động.
- User cũ giữ nguyên business ID, roles, permissions, org membership và audit.
- Admin không có MFA bị `403`; admin có MFA hợp lệ được phép.
- CSRF, CORS, rate limit và logout regression pass.
- Hai replica dùng cùng key material và JWKS ổn định.
- Rotate signing key với thời gian overlap: token ký bằng key cũ vẫn valid đến hết TTL, token mới dùng `kid` mới.
- Authorization code replay thất bại; refresh token reuse bị phát hiện và family/session bị revoke theo policy.
- Password change, disable/ban và MFA reset thu hồi session đúng thời hạn cam kết.
- Account endpoints mutation không nằm trong CSRF exemption rộng `/auth*`.
- Rollback về Keycloak đã được diễn tập trên staging.

## 12. Test matrix tối thiểu

| Nhóm | Trường hợp bắt buộc |
|---|---|
| Register | email mới, duplicate/case-variant, password yếu, terms thiếu, request song song |
| Email | confirm hợp lệ/hết hạn/replay, resend/forgot không lộ account |
| Login | đúng/sai password, lockout, banned/disabled, email chưa verify |
| MFA | setup-confirm, OTP sai/hết cửa sổ/replay, recovery code one-time, disable/reset cần recent MFA |
| OIDC | state sai, PKCE sai, redirect URI sai, code replay, client/scope không được phép |
| JWT | issuer/audience/signature/expiry/kid rotation, claim destination không rò PII |
| Session | guest→user, refresh, logout, revoke-all, expiry, hai replica |
| Authorization | role/permission/org scope không đổi; admin thiếu MFA `403` |
| CSRF/CORS | thiếu/sai token, origin lạ, preflight, register/login/logout/reset/MFA |
| Migration | giữ UUID, duplicate email, rerun idempotent, partial failure rollback, reconciliation |
| Rollback | issuer switch-back, session legacy grace window, không duplicate user |

## 13. Definition of done và thứ tự triển khai

1. ADR chốt browser BFF flow, issuer, token format, MFA MVP và password migration.
2. Migration `auth` schema được review SQL và chạy được trên empty DB lẫn DB hiện có.
3. Account lifecycle + email/outbox + TOTP hoạt động ở integration test PostgreSQL thật.
4. OpenIddict authorize/token/revoke/discovery/JWKS hoạt động với PKCE và certificate production-like.
5. Session/RBAC/CSRF regression pass; dual issuer và reconciliation pass.
6. Canary, key rotation và rollback được diễn tập staging có bằng chứng.
7. Chỉ sau đó mới mở registration và chuyển production issuer.

## 14. Kết luận

Migration này cho phép custom toàn bộ UI đăng ký/đăng nhập/MFA, nhưng vẫn dùng chuẩn OAuth/OIDC thay vì tự viết protocol. Phần tốn công nhất không phải thay `JwtBearer`, mà là password migration, MFA enrollment, signing-key lifecycle, user mapping và cutover/rollback. Không mở production registration trước khi hoàn tất các gate trong checklist trên.
