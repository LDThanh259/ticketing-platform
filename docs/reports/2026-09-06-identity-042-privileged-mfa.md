# Bàn giao IDENTITY-042 — MFA bắt buộc cho vai trò đặc quyền

- Ngày: 2026-09-06
- Branch: `identity-042-privileged-mfa` (base: `develop` @ `8c425b8`)
- Task: IDENTITY-042 — phase 2 (Danh tính và quyền), P0
- Trạng thái: **code + test pass local; phần ops realm import/ép MFA đã xác minh trên Keycloak 26 —
  CHƯA đóng go-live do BLOCKER claim** (Keycloak 26 stock không phát amr/acr phân biệt OTP —
  xem mục "Yêu cầu 3").

## Contract và quyết định

- **Kết quả cần đạt (contract):** thao tác đặc quyền chỉ được phép khi phiên đã xác thực MẠNH,
  bằng chứng MFA được ĐỌC TỪ TOKEN DO SERVER VALIDATE; không tin claim/acr/amr do client gửi.
- **Tập vai trò đặc quyền (chốt):** `admin`, `support` (SeedCatalog, vai trò global seed có
  identity permission — support có lock user/đọc audit = action nhạy cảm cần step-up theo
  docs/security §5) và `org_owner` (MVP scope: MFA bắt buộc cho Organizer Owner). Lưu ở
  `MfaOptions.PrivilegedRoles`, dùng cho log audit và tài liệu; quyết định deny **fail-closed theo
  endpoint đã khai `[Authorize(Policy="PrivilegedMfa")]`**, không phụ thuộc runtime vào danh sách role.
- **Bằng chứng MFA:** claim `acr` ∈ `VerifiedAcrValues` (mặc định `phr`) HOẶC `amr` chứa bất kỳ
  giá trị ∈ `MfaAmrValues` (mặc định `mfa`/`otp`/`webauthn`). Cấu hình theo realm qua section
  `Identity:Mfa` — không hardcode giá trị realm trong logic.
- **Nguồn bằng chứng (server-side):** (1) session BFF — token lưu phía server do BFF nhận từ token
  endpoint Keycloak (browser chỉ giữ opaque session secret, tra cứu bằng hash); (2) bearer JWT —
  JwtBearer validate chữ ký/issuer/audience/lifetime trước khi claim vào principal. Không tồn tại
  đường nào client tự đưa claim vào principal (cookie là secret random; JWT tự ký bị 401 — có test).
- **Điểm áp dụng policy:** 4 controller admin trong module Identity — `AdminUsersController`,
  `AdminRolesController`, `AdminOrgsController`, `AuditController` (endpoint identity admin đang tồn
  tại trong code; review/refund endpoint chưa có — xem Rủi ro).

## Tài liệu đã đọc (tái lập)

- `docs/README.md`, `docs/00-tong-quan/ke-hoach-trien-khai-toan-project.md` (Prompt agent, Quy tắc bàn giao),
  `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (dòng IDENTITY-042),
  `docs/00-tong-quan/goi-viec.md` (WP-IDENTITY-042), `docs/module-identity/01-nghiep-vu.md`,
  `02-ky-thuat.md` (mục IDENTITY-042 + Phụ lục), `03-trien-khai.md` (nghiệm thu + rollback),
  `docs/security/authentication-authorization.md`, `docs/security/threat-model.md`,
  `docs/product/mvp-scope.md`, `docs/adr/002-bff-authentication.md`, `infra/keycloak/realm-export.json`.
- Mã nguồn: toàn bộ `production/backend/src/Modules/Ticketing.Identity` (auth/session/policy/seed/options),
  pipeline `Ticketing.Api/Program.cs`, `Ticketing.Infrastructure/Middleware/ApiProblem.cs`,
  `CorrelationIdMiddleware.cs`, `CsrfMiddleware.cs`, controller Catalog/Map/Media dùng `RequirePermission`
  (để xác định endpoint đặc quyền hiện có), test hiện tại trong `production/tests/`.

## File production đã đổi

| File | Thay đổi | Lý do |
|---|---|---|
| `Ticketing.Identity/MfaOptions.cs` (mới) | Options `Identity:Mfa` (Enabled, VerifiedAcrValues, MfaAmrValues, PrivilegedRoles) | Policy mapping verified acr/amr theo realm, không hardcode |
| `Ticketing.Identity/Infrastructure/AuthenticationStrengthEvaluator.cs` (mới) | Đánh giá strong/not-strong từ claim acr/amr + helper lấy role claims | Yêu cầu 1 — mapping phía server |
| `Ticketing.Identity/Domain/PrivilegedMfaRequirement.cs` (mới) | Requirement cho policy | Yêu cầu 2 |
| `Ticketing.Identity/Infrastructure/PrivilegedMfaAuthorizationHandler.cs` (mới) | Handler: deny fail-closed khi thiếu MFA; log access/deny (actor, path, roles, acr, amr); feature off = fail-open | Yêu cầu 2 + 5 + 6 |
| `Ticketing.Identity/IdentityModuleExtensions.cs` | Bind `MfaOptions`; `AddPolicy("PrivilegedMfa", ...)`; đăng ký handler | Đăng ký policy |
| `Ticketing.Identity/Application/SessionService.cs` | `GetPrincipalFromSession`: bổ sung acr/amr từ access token khi id_token thiếu | Evidence MFA đầy đủ từ token server |
| `Api/AdminUsersController.cs`, `AdminRolesController.cs`, `AdminOrgsController.cs`, `AuditController.cs` | Thêm `[Authorize(Policy = "PrivilegedMfa")]` | Áp chặn endpoint đặc quyền |
| `Ticketing.Api/appsettings.json` | Section `Identity:Mfa` mẫu (Enabled=true, danh sách acr/amr/roles) | Cấu hình mặc định + tài liệu |
| Test: `tests/MfaPrivilegedPolicyTests.cs` (mới), `tests/AuthenticationStrengthTests.cs` (mới), `tests/TestSessionFactory.cs`, `tests/AdminApiTests.cs` | Test MFA policy (HTTP) + evaluator/merge (unit); helper session MFA; AdminApiTests dùng session MFA | Bằng chứng âm tính + regression |

**Migration:** không có — policy/claims thuần, không cần lưu trạng thái mới (token đã lưu server-side
trong session; evidence đọc lại mỗi request). Rollback: revert commit; hạ feature bằng
`Identity:Mfa:Enabled=false` (fail-open) mà không cần đổi DB.

## Test command và kết quả

```text
$env:MSBUILDDISABLENODEREUSE='1'
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

# MFA mới (HTTP integration + unit)
dotnet test production/tests/Ticketing.Api.Tests.csproj -m:1 -nodeReuse:false `
  --filter "FullyQualifiedName~MfaPrivilegedPolicyTests|FullyQualifiedName~AuthenticationStrengthTests"
→ Passed: 24, Failed: 0

# Regression auth/session/admin (không chạm DB Postgres)
dotnet test production/tests/Ticketing.Api.Tests.csproj --no-build -m:1 -nodeReuse:false `
  --filter "FullyQualifiedName~OrgAuthorizationTests|...~AdminApiTests|...~SessionServiceTests|...~SessionLifecycleTests|...~SessionServiceLifecycleTests|...~AuthorizationDecisionServiceTests|...~ProblemDetailsContractTests|...~RateLimitTests|...~SessionServiceIntrospectionTests|...~RbacServiceTests|...~AdminUserServiceTests"
→ Passed: 93, Failed: 0

# Toàn bộ test project root
dotnet test production/tests/Ticketing.Api.Tests.csproj --no-build -m:1 -nodeReuse:false
→ Passed: 201, Failed: 4 (xem "Lỗi pre-existing" bên dưới — 4 test này fail y hệt tại base 8c425b8)
```

## Bằng chứng âm tính bắt buộc (admin không MFA bị từ chối)

Test `MfaPrivilegedPolicyTests.PrivilegedActor_WithoutMfa_IsDenied_403_ProblemJson` (actor có
permission `identity.users.read.global` + role admin trong token, session KHÔNG có acr/amr):

```text
GET /api/v1/identity/users
Cookie: ticketing_session=<opaque-secret-khong-mfa>
→ HTTP 403, Content-Type: application/problem+json
Body (đã che correlationId):
{
  "type": "https://httpstatuses.com/403",
  "title": "Forbidden",
  "status": 403,
  "code": 1003,
  "message": "Forbidden",
  "correlationId": "<random-trace-id>"
}
```

Các case đã test (24/24):
- admin có quyền, không MFA → 403 problem+json code 1003 (không lộ detail nội bộ).
- claim roles=admin nhưng thiếu acr/amr → 403.
- acr=`phr` (có MFA) → 200. amr chứa `otp` (không acr) → 200.
- amr chỉ `pwd` + acr=`1` (không trong danh sách) → 403.
- Bearer JWT TỰ KÝ khai admin + acr=phr + amr=mfa → 401 (client không tự gán được MFA).
- `Identity:Mfa:Enabled=false` (feature off/rollback) → 200.
- Tài khoản thường (customer) không MFA: `/api/v1/session` 200, `/api/org/{id}/resource`
  (member) 200 — không bị ảnh hưởng; gọi endpoint admin vẫn 403 (permission), không 500.
- Replay deny 2 lần → 2×403, session không bị revoke, đăng nhập lại với MFA được 200 (không
  side effect ngoài contract).
- Endpoint org-scoped (AdminOrgsController, org_owner/org admin) cũng 403 khi không MFA, 200 khi MFA.
- Unit: bảng acr/amr (empty/acr ngoài danh sách/password-only → not strong; phr/mfa/otp/webauthn →
  strong; so sánh case-insensitive; override VerifiedAcrValues theo môi trường); merge acr/amr từ
  access token khi id_token thiếu; id_token không bị access token ghi đè.

## Yêu cầu 3 — Keycloak realm policy (đã làm phần import + phát hiện blocker claim)

`infra/keycloak/realm-export.json` (realm `ticket-dev`, import qua `infra/docker/docker-compose.keycloak.yml`) đã được bổ sung **required action `CONFIGURE_TOTP` cho user đặc quyền `admin1`** (user `organizer1`/`testuser` giữ nguyên — tài khoản thường không bị ép). Flow conditional OTP **không cần thêm**: Keycloak 26 tạo sẵn trong browser flow `forms → "Browser - Conditional OTP" (CONDITIONAL) → "Condition - user configured" (conditional-user-configured) → OTP Form (auth-otp-form)` — user có OTP sẽ bị hỏi OTP ở mọi lần login.

### Bằng chứng (chạy Keycloak 26.0 bằng Docker, realm import sạch)

```text
# Import realm từ file đã sửa — "Realm 'ticket-dev' imported" (không lỗi)
docker logs: INFO Realm 'ticket-dev' imported / Import finished successfully

# admin1 có required action; flow conditional OTP tồn tại
GET /admin/realms/ticket-dev/users?username=admin1&exact=true -> requiredActions=["CONFIGURE_TOTP"]
GET /admin/realms/ticket-dev/authentication/flows/forms/executions
  -> Username Password Form (REQUIRED)
  -> Browser - Conditional OTP (CONDITIONAL)
     -> Condition - user configured (conditional-user-configured, REQUIRED)
     -> OTP Form (auth-otp-form, REQUIRED)

# E2E login (Authorization Code + PKCE, client ticketing-spa):
# 1) admin1 chỉ nhập password -> bị chặn: redirect tới login-actions/required-action?execution=CONFIGURE_TOTP
#    (không có token nào được cấp — MFA enrollment bắt buộc trước khi vào)
# 2) Hoàn tất enroll TOTP trong flow -> token được cấp (roles=admin)
# 3) Login steady-state password -> OTP form hiện ra -> nhập code -> token được cấp
```

### BLOCKER (phát hiện bằng thực nghiệm, không phải suy diễn)

Keycloak 26.0 **kể cả khi gắn protocol mapper AMR (`oidc-amr-mapper`) và ACR (`oidc-acr-mapper`) vào client `ticketing-spa` vẫn KHÔNG phát claim phân biệt MFA**:

```text
Login admin1 bằng password + OTP : access amr=[], acr="1"
Login customer bằng password only : access amr=[], acr="1"
```

→ `amr` luôn rỗng và `acr` luôn `"1"` (mức mặc định). Policy API hiện tại (acr trong `["phr"]` HOẶC amr chứa `mfa/otp/webauthn`) sẽ **không bao giờ pass** nếu bật `Identity:Mfa:Enabled=true` với realm stock Keycloak 26 này — admin bị khoá toàn bộ. Vì vậy **chưa thể đóng go-live** và cần quyết định (xem mục "Quyết định đang chờ" dưới đây).

### Tùy chọn đang chờ quyết định (ảnh hưởng bảo mật, không tự chọn)

- **(A) IdP-enforced at-login**: coi việc realm ép OTP lúc login (required action + conditional OTP) là đủ — đổi cơ chế policy (vd mốc "MFA tại login" ghi vào session) và chỉ cần khi role thăng cấp giữa phiên thì cưỡng chế re-login. Yếu hơn vì không có bằng chứng per-request, nhưng không cần IdP custom.
- **(B) Làm mapper/LoA riêng** để token phát claim phân biệt (chứng minh user vừa qua OTP) — giữ đúng mô hình claim-based hiện tại; cần phát triển Keycloak (SPI/script mapper/LoA) và verify riêng; giữ `Enabled=false` cho tới khi xong.
- **(C)** Giữ nguyên code claim-based + `Identity:Mfa:Enabled=true` chỉ ở môi trường đã có mapper (blocked cho tới khi (B) xong).

Khuyến nghị sơ bộ: **(B)** là đúng hướng cho mục tiêu "không bao giờ tin client + bằng chứng per-request"; tạm thời giữ `Enabled=false` ở môi trường dev (đã có sẵn switch rollback), không bật ở production tới khi có mapper được xác minh.

## Audit/log

- Allow: `Information` — "Privileged action allowed. Actor={Actor} Path={Path} Roles={Roles}
  Acr={Acr} Amr={Amr}" (correlationId tự động qua `CorrelationIdMiddleware` + Serilog).
- Deny (actor có vai trò đặc quyền): `Warning` cùng cấu trúc; deny không thuộc vai trò đặc quyền
  (dò endpoint) log `Debug` để tránh spam.
- Không ghi token/secret/OTP/payload; mã lỗi chuẩn Forbidden (1003), không lộ role/policy chi tiết.

## Rủi ro còn lại / việc chưa đủ bằng chứng

1. **Blocker claim (xem mục "Yêu cầu 3")**: realm `ticket-dev` đã ép enroll OTP cho admin1 (import
   xác minh), nhưng Keycloak 26 stock không phát amr/acr phân biệt dù có gắn mapper AMR/ACR → chưa
   thể bật `Identity:Mfa:Enabled=true` an toàn ở môi trường có Keycloak; chờ quyết định A/B/C.
2. **Smoke staging với Keycloak thật chưa chạy** (mới xác minh trên Keycloak container cục bộ:
   import, forced CONFIGURE_TOTP, login OTP; chưa chạy qua ingress/nginx production và chưa đo).
3. **Endpoint review/refund chưa tồn tại trong code** (CATALOG-017 approve/reject; refund ở
   Payment phase) → chưa áp được policy lên chúng; seed key `catalog.events.approve.global` /
   `refund.approve` đã sẵn sàng. Task Catalog/Payment sau phải thêm `[Authorize(Policy="PrivilegedMfa")]`.
4. **Lỗi pre-existing trên base (không phải do task này, đã tái lập tại 8c425b8):**
   - `SeedCatalogTests.AdminRole_HasAllGlobalPermissions`, `IdentitySeederTests.InMemorySeeder_...` —
     expectation seed cũ không khớp SeedCatalog hiện tại (27 vs 34) → cần task dọn test seed.
   - `OutboxLeaseTests.Postgres_ClaimUsesAtomicLease_...`, `Postgres_WriteOnSharedTransaction_...` —
     integration cần PostgreSQL; khi không mở được DB test tự "pass" bằng early-return, khi chạm DB
     dev (localhost:5432) fail vì dữ liệu còn sót trong bảng dùng chung.
5. UI chưa có gợi ý step-up (frontend đọc `authStrength` của `/api/v1/session` hiện chỉ là
   "oidc") — đề xuất bổ sung trường trạng thái MFA khi làm FRONTEND phase.

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: dòng IDENTITY-042 → TRIỂN KHAI DỞ DANG/THIẾU SÓT
  (code + test local pass; còn realm policy Keycloak + smoke staging).

## Đề xuất task kế tiếp

- Cấu hình realm Keycloak MFA (ops/infra) + smoke staging IDENTITY-042, hoặc sang CATALOG-017
  (approve/reject endpoint) để hoàn tất mặt "review" của policy đặc quyền.
