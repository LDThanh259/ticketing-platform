# Identity — Accounts, login and sessions

## Chức năng

1. Account profile, registration, email confirmation and password recovery/change (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:25-104`).
2. Password + MFA login and MFA enrollment/recovery codes (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:106-236`).
3. External OIDC login/callback/logout, OpenIddict routes and session refresh/list (`production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:23-134`; `production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:34-52`; `production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs:15,107-108`).

Account login can use local email/password or a configured external identity provider. Local login first returns either a signed-in result or HTTP 202 with a short-lived MFA challenge; successful MFA consumes the challenge and establishes the signed-in session. Session cookie is HttpOnly, SameSite=Lax and expires with the stored session. The GET session endpoint is also the guest-session bootstrap: if the cookie is absent/invalid it creates a guest session and returns its session payload, so it is not a “list all sessions” API (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:106-156,238-299`; `production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:34-49,174-184`; `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:39-42,267-273,311-336`).

## Endpoints

Controller route declarations: `production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:15`, `production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:9`, `production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:11`; OpenIddict uses absolute routes (`production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs:15,107-108`).

| Method / path | Handler; request → response | Quyền/lỗi / ghi |
|---|---|---|
| GET `/api/v1/account/profile` | `GetProfile`; no body → `AccountProfileDto` (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:25`). | Authenticated; 401 if no subject; read current profile. |
| PUT `/api/v1/account/profile` | `UpdateProfile`; body `{displayName,expectedRowVersion}`; display name is 1–100 characters; response has updated display name, email and new row version (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:44-70`; DTO `production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:303-306`). | Authenticated. Version mismatch prevents lost update; blank/too-long name or stale version returns validation/conflict. Updates public identity profile. |
| POST `/api/v1/account/register` | `Register`; body `{email,password,displayName?,termsVersion}`. Returns action status/code/message; does not return password or auth token (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:73-75`; request/response `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:33,41`). | Anonymous. Creates an unconfirmed credential, public profile and customer role when configured, then queues confirmation in one DB transaction. Missing email/password/terms returns 400; duplicate email intentionally gets the same neutral accepted response to avoid account enumeration (`production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:90-140`). |
| POST `/api/v1/account/confirm-email` | `ConfirmEmail`; body `{userId,token}`; returns generic action status/code/message (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:77-79`; request/response `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:35,41`). | Anonymous. Service verifies one-use/unexpired token and activates/marks email confirmed; invalid or expired token returns invalid-token error. |
| POST `/api/v1/account/resend-confirmation` | `ResendConfirmation`; body `{email}`; returns generic action result, intentionally not a user profile (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:81-83`; request `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:34`). | Anonymous. Queues another confirmation message when account is eligible; email send/queue delivery depends on configured outbox/mail worker. |
| POST `/api/v1/account/forgot-password` | `ForgotPassword`; body `{email}`; returns generic action result (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:85-87`; request `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:36,41`). | Anonymous. Uses a neutral response so caller cannot infer whether the email belongs to an account; eligible account receives password-reset work through configured flow. |
| POST `/api/v1/account/reset-password` | `ResetPassword`; body `{userId,token,newPassword}`; returns action status/code/message (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:89-91`; request `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:37,41`). | Anonymous reset-token flow. Invalid/expired/reused token or password-policy violation returns a mapped error; success updates password/security state, clears forced-reset flag and revokes/ends old sessions according to service flow (`production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:195-220`). |
| POST `/api/v1/account/change-password` | `ChangePassword`; body `{userId,currentPassword,newPassword}`; response action result (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:93-104`; request `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:38,41`). | Authenticated; current actor ID controls target (request UserId is not used to choose another account). 401 without actor; current password/policy failures return account problem; success changes password and invalidates old session credentials. |
| POST `/api/v1/account/login` | `Login`; body `{email,password,continueUrl?}`; `continueUrl` defaults `/` and must be a relative path. Returns HTTP 200 with continue URL on direct success, or 202 with `requiresMfa` and challenge ID when MFA is enabled (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:106-139`; request/result `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:39,42`). | Anonymous. Invalid credentials/locked/unconfirmed account use login problem; failed password increments Identity failure state. Direct login sets session/cookie; MFA path waits for the MFA endpoint. |
| POST `/api/v1/account/login/mfa` | `VerifyLoginMfa`; body `{challengeId,code}`; returns HTTP 200/continue URL if valid (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:141-157`; request `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:40,42`). | Anonymous challenge flow; challenge is short-lived/single-use; accepts authenticator code or recovery code. Invalid/expired challenge/code returns login failure; success completes sign-in. |
| GET `/api/v1/account/mfa/status` | MFA status; no body → `{enabled}` (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:159-176`). | Authenticated; 401 without current user. |
| POST `/api/v1/account/mfa/setup` | `SetupMfa`; no body → shared key/authenticator URI (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:178-195`). | Authenticated; 401/service errors; creates pending MFA secret. |
| POST `/api/v1/account/mfa/confirm` | `ConfirmMfa`; `{code}` → recovery codes/result (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:197-209`). | Authenticated; verifies code and enables MFA; errors via `MfaCodesResult`. |
| POST `/api/v1/account/mfa/disable` | `DisableMfa`; no body → action result (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:211-222`). | Authenticated; service receives evaluated strong-auth flag; may reject weak recent auth. |
| POST `/api/v1/account/mfa/recovery-codes/regenerate` | `RegenerateRecoveryCodes`; no body → recovery codes (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:224-236`). | Authenticated + strong-auth evaluated by service; replaces stored codes. |
| GET `/auth/login` | `Login`; begins external provider challenge (`production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:23`). | Auth challenge/redirect; provider configuration required. |
| GET `/auth/callback` | `Callback`; consumes external identity response (`production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:75`). | Correlation/state/provider failures handled by auth middleware/controller; creates/updates account session and redirects. |
| POST `/auth/logout` | `Logout`; ends local/external session (`production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:134`). | Authenticated session; clears cookie/session; external IdP logout depends on scheme. |
| GET `/api/v1/session` | `GetSession`; reads `ticketing_session` cookie; returns current user/guest session payload and effective permission context. If cookie missing/invalid, creates a guest session, sets cookie and returns guest payload (`production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:34-49`; cookie options `:174-184`). | No prior login required for guest bootstrap. User-session payload is derived from stored session and current authorization decision; read may create a guest session row. |
| POST `/api/v1/session/refresh` | `Refresh`; no JSON body; reads session cookie and returns `{refreshed:true,authStrength,expiresAt}` plus renewed cookie on success (`production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:52-95`; service `production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs:150-192`). | Requires a cookie. Missing/expired session, blocked user or missing/invalid refresh token returns 401 and deletes/revokes the cookie session; identity-provider outage returns 503. Guest session refresh renews its expiry. |
| GET `/connect/authorize` | OpenIddict authorize endpoint (`production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs:15`). | OIDC protocol route; OpenIddict validation/challenge behavior. |
| GET `/connect/logout` | OIDC logout endpoint (`production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs:107-108`). | OIDC logout protocol. |
| POST `/connect/logout` | Same logout endpoint, POST form (`production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs:107-108`). | OIDC logout protocol; clears session/tokens through OpenIddict. |

## Luồng xử lý và schema

HTTP action gọi IAccountService, ánh xạ AccountActionResult thành HTTP/problem response; login/MFA gọi sign-in sau khi service trả user result, tạo session/cookie state. Local credential dùng UserManager/AuthDbContext; profile/session projection dùng IdentityDbContext/ISessionStore; external login đi qua authentication/OpenIddict redirect/callback (AccountController.cs:106-156,238-299; AuthDbContext.cs:22-102).

| Schema.bảng | Cột và kiểu | Khóa/quan hệ/constraint |
|---|---|---|
| **public.users** | id UUID; external_subject text NOT NULL; email/display_name text?; status text NOT NULL default active; security_stamp text?; locked_until timestamptz?; lock_reason/ban_reason text?; failed_login_count integer default 0; last_failed_login_at/last_login_at timestamptz?; row_version integer default 1; created_at/updated_at timestamptz | PK id; unique external_subject; check status ∈ active/locked/banned/disabled/pending (IdentityDbContext.cs:30-50,240-254). |
| **public.sessions** | id UUID; id_hash text NOT NULL; user_id/guest_id UUID?; external_subject text?; auth_strength text default oidc; encrypted access/refresh/ID token and csrf hash text?; expires_at/last_seen_at/created_at timestamptz; revoked_at timestamptz?; row_version integer default 1 | PK id; unique id_hash; partial indexes cho session chưa revoked theo expiry và user; check cần user_id hoặc guest_id. user_id không có FK users được khai báo ở mapping (IdentityDbContext.cs:52-77). |
| **auth.users** | id uuid; user_name, normalized_user_name, email, normalized_email varchar(256)?; email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled bool; password_hash, security_stamp, concurrency_stamp, phone_number text?; lockout_end timestamptz?; access_failed_count integer; legacy_keycloak_subject varchar(512)?; password_reset_required bool default true; created_at/updated_at timestamptz default now() | PK id; partial unique normalized_email và legacy subject (AuthDbContext.cs:26-64; 20260906110756_InitialAuthSchema.cs:80-108). |
| **auth.roles** | id UUID; name, normalized_name varchar(256)?; concurrency_stamp text? | PK id; unique index normalized_name; Identity role store (20260906110756_InitialAuthSchema.cs:66-73,335-340). |
| **auth.user_claims** | id integer; user_id UUID; claim_type, claim_value text? | PK id; FK user_id→users CASCADE; index user_id (20260906110756_InitialAuthSchema.cs:160-178,342-346). |
| **auth.user_logins** | login_provider, provider_key text; provider_display_name text?; user_id UUID | PK ghép (login_provider,provider_key); FK user_id→users CASCADE; index user_id (20260906110756_InitialAuthSchema.cs:183-200,348-352). |
| **auth.user_roles** | user_id, role_id UUID | PK ghép; FK user_id→users và role_id→roles CASCADE; index role_id (20260906110756_InitialAuthSchema.cs:205-227,354-358). |
| **auth.role_claims** | id integer; role_id UUID; claim_type, claim_value text? | PK id; FK role_id→roles CASCADE; index role_id (20260906110756_InitialAuthSchema.cs:137-155,329-333). |
| **auth.user_tokens** | user_id UUID; login_provider, name text; value text? | PK ghép (user_id,login_provider,name); FK user_id→users CASCADE (20260906110756_InitialAuthSchema.cs:232-249). |
| **auth.openiddict_applications** | Id UUID; ApplicationType varchar(50)?; ClientId varchar(100)?; ClientSecret text?; ClientType,ConcurrencyToken,ConsentType varchar(50)?; DisplayName/DisplayNames/JsonWebKeySet/Permissions/PostLogoutRedirectUris/Properties/RedirectUris/Requirements/Settings text? | PK Id; index ClientId; tài liệu client OAuth/OIDC (20260906110756_InitialAuthSchema.cs:19-38,290-296). |
| **auth.openiddict_authorizations** | Id, ApplicationId UUID?; ConcurrencyToken varchar(50)?; CreationDate timestamptz?; Properties/Scopes text?; Status,Type varchar(50)?; Subject varchar(400)? | PK Id; FK ApplicationId→openiddict_applications; index ApplicationId+Status+Subject+Type (20260906110756_InitialAuthSchema.cs:111-133,297-302). |
| **auth.openiddict_scopes** | Id UUID; ConcurrencyToken varchar(50)?; Description/Descriptions/DisplayName/DisplayNames/Properties/Resources text?; Name varchar(200)? | PK Id; index Name (20260906110756_InitialAuthSchema.cs:46-58,303-309). |
| **auth.openiddict_tokens** | Id, ApplicationId UUID; AuthorizationId UUID?; ConcurrencyToken varchar(50)?; CreationDate/ExpirationDate/RedemptionDate timestamptz?; Payload/Properties text?; ReferenceId varchar(100)?; Status varchar(50)?; Subject varchar(400)?; Type varchar(150)? | PK Id; FK ApplicationId→applications, AuthorizationId→authorizations; indexes ApplicationId+Status+Subject+Type, AuthorizationId, ReferenceId. Type được migration sau nới từ varchar(50) lên varchar(150) (20260906110756_InitialAuthSchema.cs:254-286,310-328; 20261021144553_OpenIddictTokenTypeMaxLength150.cs:13-23). |
| **public.outbox_events** | id uuid; event_type text; payload_json jsonb; status text default pending; retry_count integer default 0; created_at timestamptz; published_at timestamptz? | PK id; check status pending/published/failed; index (status,created_at); account confirmation/password events are queued here (IdentityDbContext.cs:221-234). |

Một người dùng có hai vùng dữ liệu khác mục đích: auth.users chứa credential/đăng nhập; public.users chứa profile/trạng thái/quyền ứng dụng. Nối chúng bằng external subject/identity service, không có FK cross-schema trong các context này. RBAC/grants và organization columns được mô tả tại [Users and RBAC](users-rbac.md), [Organizations](organizations.md).

### Sơ đồ lưu trữ tài khoản và phiên

```mermaid
flowchart LR
    AUTH["auth.users<br/>mật khẩu, email xác minh, MFA"]
    PUBLIC["public.users<br/>profile, status, lock/ban, login audit"]
    SESS["public.sessions<br/>hash cookie, user/guest, token mã hóa, expiry/revoke"]
    OUT["public.outbox_events<br/>email/password event đang chờ gửi"]
    IDP["Identity service / external subject"]
    AUTH -. "liên kết bởi luồng identity; không có FK" .-> IDP
    IDP -. "cùng người dùng; không có FK giữa 2 schema" .-> PUBLIC
    PUBLIC -. "user_id là tham chiếu logic; mapping không tạo FK" .-> SESS
    PUBLIC --> OUT
```

Sơ đồ phân biệt credential với profile/session; đường nét đứt là liên hệ nghiệp vụ, không phải FK SQL. Cấu trúc `auth.users` và `public.users` ở bảng schema phía trên; các bảng phụ ASP.NET Identity/OpenIddict được tạo trong schema `auth`.

### Sơ đồ quan hệ trong schema `auth`

```mermaid
erDiagram
    AUTH_USERS ||--o{ AUTH_USER_CLAIMS : user_id
    AUTH_USERS ||--o{ AUTH_USER_LOGINS : user_id
    AUTH_USERS ||--o{ AUTH_USER_ROLES : user_id
    AUTH_ROLES ||--o{ AUTH_USER_ROLES : role_id
    AUTH_ROLES ||--o{ AUTH_ROLE_CLAIMS : role_id
    AUTH_USERS ||--o{ AUTH_USER_TOKENS : user_id
    OPENIDDICT_APPLICATIONS ||--o{ OPENIDDICT_AUTHORIZATIONS : application_id
    OPENIDDICT_APPLICATIONS ||--o{ OPENIDDICT_TOKENS : application_id
    OPENIDDICT_AUTHORIZATIONS o|--o{ OPENIDDICT_TOKENS : authorization_id
    AUTH_USERS {
        uuid id PK
        string normalized_email
        string password_hash
        bool email_confirmed
        string legacy_keycloak_subject
    }
    AUTH_ROLES {
        uuid id PK
        string normalized_name
    }
    AUTH_USER_CLAIMS {
        int id PK
        uuid user_id FK
        text claim_type
        text claim_value
    }
    AUTH_USER_LOGINS {
        text login_provider PK
        text provider_key PK
        uuid user_id FK
    }
    AUTH_USER_ROLES {
        uuid user_id PK
        uuid role_id PK
    }
    AUTH_ROLE_CLAIMS {
        int id PK
        uuid role_id FK
        text claim_type
        text claim_value
    }
    AUTH_USER_TOKENS {
        uuid user_id PK
        text login_provider PK
        text name PK
        text value
    }
    OPENIDDICT_APPLICATIONS {
        uuid id PK
        string client_id
        text redirect_uris
        text permissions
    }
    OPENIDDICT_AUTHORIZATIONS {
        uuid id PK
        uuid application_id FK
        string subject
        string status
        text scopes
    }
    OPENIDDICT_SCOPES {
        uuid id PK
        string name
        text resources
    }
    OPENIDDICT_TOKENS {
        uuid id PK
        uuid application_id FK
        uuid authorization_id FK
        string reference_id
        string type
    }
```

Các quan hệ trong sơ đồ là FK trong `auth`; token có thể không gắn authorization. Các cột còn lại của từng bảng được liệt kê đầy đủ tại bảng schema ngay phía trên, và cột/kiểu hiện hành lấy từ migration cuối cùng (không phải từ DB production đang chạy).

### Diễn biến schema qua migrations

| Mốc | Thay đổi cấu trúc |
|---|---|
| Identity application store | **Trước:** chưa có bảng identity ứng dụng. **Sau:** tạo `public.users`, `public.sessions`, `public.organizations`; thêm unique external-subject/session-hash/organization-slug và index expiry (20260815095951_InitialIdentitySchema.cs:14-101). |
| Liên kết session với external identity | **Trước:** session chưa lưu external identity subject. **Sau:** thêm `sessions.external_subject` (20260816054335_AddSessionsExternalSubject.cs:13-21). |
| Profile/RBAC/audit | **Trước:** user chưa có đủ normalized/security/login/lock/ban/version fields, chưa có audit/member/grant tables. **Sau:** thêm các cột account security và row version; tạo audit_logs, organization_members, roles, permissions, role_permissions, user_roles, user_permissions cùng constraints/index (20260816055612_AddIdentityRbacSchema.cs:15-82,87-296). |
| OAuth/OIDC credential store | **Trước:** chưa có credential schema chuẩn hóa cho password/OIDC client/token. **Sau:** tạo schema `auth` gồm ASP.NET Identity users/roles/claims/logins/tokens và OpenIddict applications/authorizations/scopes/tokens (20260906110756_InitialAuthSchema.cs:16-110,231-403). |
| OpenIddict token type | **Trước:** cột token `Type` giới hạn dưới 150 ký tự. **Sau:** mở giới hạn thành 150 ký tự để lưu thêm loại token (20261021144553_OpenIddictTokenTypeMaxLength150.cs:13-27). |

Migrations của application store nằm ở production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/; auth/OIDC có migration riêng ở Infrastructure/Persistence/Auth/Migrations/. Đây là schema theo migration code; áp dụng thực tế còn phụ thuộc môi trường triển khai.

## Thay đổi dữ liệu và side effect

| Luồng | INSERT/UPDATE và cột | Nguồn/điều kiện | Transaction/side effect |
|---|---|---|---|
| Register | INSERT auth.users (username/email/normalized email/password hash/confirmation flags); INSERT public.users; có thể INSERT customer grant; INSERT confirmation outbox event | Email/display name/password/terms từ request; normalized email/password hash do Identity; account bắt đầu chưa xác nhận (AccountService.cs:90-140). | Một DB transaction bao credential, profile/role và outbox enqueue. Email gửi sau qua worker/outbox, không chạy SMTP ngay trong transaction. |
| Confirm email | UPDATE auth.users.EmailConfirmed; UPDATE public.users.status='active', updated_at=now() | UserId/token confirmation; chỉ token hợp lệ và email chưa confirm (AccountService.cs:158-177). | Một transaction bao confirm + active status. |
| Forgot/resend password | SELECT auth.users; INSERT outbox event với reset/confirmation intent | Email đã normalize; chỉ enqueue nếu account tồn tại/đã confirmed theo luồng, response không tiết lộ tồn tại account (AccountService.cs:143-192). | Mail delivery asynchronous; audit/provider result không thể rollback enqueue sau khi worker gửi. |
| Reset/change password | UPDATE auth.users.PasswordHash/SecurityStamp/PasswordResetRequired; INSERT password-changed outbox event; sau commit UPDATE sessions.revoked_at cho mọi session user | Password/token từ request và Identity validation; reset clear PasswordResetRequired. Session revoke buộc đăng nhập lại (AccountService.cs:195-235; SessionService.cs:323-350; SessionStore.cs:184-197). | Password+outbox trong transaction; revoke session sau commit. Provider/mail send không nằm trong cùng commit (AccountService.cs:203-220). |
| Sign-in / refresh | INSERT hoặc upsert sessions: id_hash, user_id/guest_id, auth_strength, external_subject, encrypted tokens, expires_at, revoked_at=NULL, last_seen_at. Login service cũng cập nhật login/failure counters ở user theo kết quả auth | Session secret được hash; access/refresh/id token được encrypt; expiry và actor/subject từ sign-in/IdP; conflict theo id_hash phục hồi cùng session (SessionStore.cs:82-119; SessionService.cs:150-250). | Session row được lưu bằng PostgreSQL store; refresh có network call tới IdP trước khi lưu token mới, nên không atomic với IdP. |
| Guest session | INSERT/upsert sessions với guest_id, auth_strength=guest, expires_at ~6h, không có user/token | Server tạo guest UUID + random session secret (SessionService.cs:132-145; SessionStore.cs:82-119). | Lưu DB qua session store. |
| Logout/revoke | UPDATE sessions.revoked_at=now() cho hash session; revoke-all theo user_id | Session ID hash hoặc actor user; chỉ row chưa revoked (SessionStore.cs:169-197). | Có thể gọi IdP revoke endpoint với refresh token; provider revoke là side effect ngoài DB (SessionService.cs:277-323). |

Session data stores a hash of cookie/session ID and encrypted tokens, not raw session secret/token. Password/outbox writes use DB transaction where stated; the external email/IdP operations and subsequent session revocation are not one atomic transaction across systems.

## Chưa rõ

Một số tổ hợp error code/message được chuẩn hóa bởi `AccountActionResult` và global `ApiProblem`; vì vậy không thể xác định body lỗi riêng cho từng SMTP/OIDC provider chỉ từ controller (`production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs:265-299`). Các trường permission trong session payload được ghép tại `SessionPayloadAsync`; cấu hình provider và implementation đang chạy cần kiểm tra runtime (`production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:98-166`; `production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs:150-192`).


