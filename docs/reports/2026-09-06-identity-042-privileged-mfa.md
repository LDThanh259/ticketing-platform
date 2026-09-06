# Bàn giao IDENTITY-042 — MFA bắt buộc cho vai trò đặc quyền

- Ngày: 2026-09-06
- Branch: `identity-042-privileged-mfa` (base: `develop` @ `8c425b8`)
- Task: IDENTITY-042 — phase 2 (Danh tính và quyền), P0
- Trạng thái: **code + test pass local — CHƯA đóng go-live**: còn thiếu realm policy Keycloak
  (nằm ngoài code hoặc phải cấu hình trong `infra/keycloak`), smoke staging với IdP thật, và áp
  policy cho endpoint review/refund khi Catalog/Payment phase tạo chúng (endpoint chưa tồn tại).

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

## Yêu cầu 3 — Keycloak realm policy (chưa làm trong repo, ghi rõ)

`infra/keycloak/realm-export.json` (realm `ticket-dev`, import qua
`infra/docker/docker-compose.keycloak.yml`) hiện CHƯA có MFA: realm chỉ có role customer/organizer/
admin và client `ticketing-spa` mapper roles/audience; không có conditional flow/OTP/required action
MFA, không có mapper `acr`. Cần cấu hình ở ops/Keycloak (đề xuất):
1. Browser flow: thêm conditional subflow "OTP for privileged" — điều kiện "user role" trùng
   `admin`/`support`/`org_owner` → yêu cầu OTP (hoặc WebAuthn). Non-privileged không bị step-up.
2. Đảm bảo ID token/access token chứa claim `amr` (Keycloak tự thêm method như `pwd`+`otp`/
   `webauthn` sau conditional OTP) và `acr` tương ứng (mặc định API công nhận `phr`; realm dùng
   giá trị khác thì thêm vào `Identity:Mfa:VerifiedAcrValues`).
3. Required action `CONFIGURE_TOTP`/WebAuthn cho user đặc quyền; policy session ngắn cho privileged
   portal theo docs/security §3 (khuyến nghị vận hành, ngoài phạm vi code này).
4. Verify: đăng nhập user `admin1` không OTP → token thiếu amr mfa → admin endpoint trả 403;
   sau khi enroll OTP + login → token có `amr` chứa `otp` → endpoint 200. Test thủ công này phải
   chạy ở staging trước khi đóng go-live.

## Audit/log

- Allow: `Information` — "Privileged action allowed. Actor={Actor} Path={Path} Roles={Roles}
  Acr={Acr} Amr={Amr}" (correlationId tự động qua `CorrelationIdMiddleware` + Serilog).
- Deny (actor có vai trò đặc quyền): `Warning` cùng cấu trúc; deny không thuộc vai trò đặc quyền
  (dò endpoint) log `Debug` để tránh spam.
- Không ghi token/secret/OTP/payload; mã lỗi chuẩn Forbidden (1003), không lộ role/policy chi tiết.

## Rủi ro còn lại / việc chưa đủ bằng chứng

1. **Realm policy Keycloak chưa cấu hình** — khi `Enabled=true` và realm chưa ép MFA, admin sẽ bị
   chặn toàn bộ endpoint admin (đúng ý đồ feature nhưng phải đưa realm policy lên trước khi bật
   ở production; rollback nhanh bằng `Identity:Mfa:Enabled=false`).
2. **Smoke staging với Keycloak thật chưa chạy** (sandbox không có IdP/DB): chỉ có bằng chứng
   WebApplicationFactory (in-memory) + build.
3. **Endpoint review/refund chưa tồn tại trong code** (CATALOG-017 approve/reject; refund ở
   Payment phase) → chưa áp được policy lên chúng; seed key `catalog.events.approve.global` /
   `refund.approve` đã sẵn sàng. Task Catalog/Payment sau phải thêm `[Authorize(Policy="PrivilegedMfa")]`.
4. **Giá trị acr/amr mặc định giả định realm chuẩn Keycloak** (`phr`, `otp`...) — phải đối chiếu với
   realm thật và ghi override qua `Identity:Mfa`.
5. **Lỗi pre-existing trên base (không phải do task này, đã tái lập tại 8c425b8):**
   - `SeedCatalogTests.AdminRole_HasAllGlobalPermissions`, `IdentitySeederTests.InMemorySeeder_...` —
     expectation seed cũ không khớp SeedCatalog hiện tại (27 vs 34) → cần task dọn test seed.
   - `OutboxLeaseTests.Postgres_ClaimUsesAtomicLease_...`, `Postgres_WriteOnSharedTransaction_...` —
     integration cần PostgreSQL; khi không mở được DB test tự "pass" bằng early-return, khi chạm DB
     dev (localhost:5432) fail vì dữ liệu còn sót trong bảng dùng chung.
6. UI chưa có gợi ý step-up (frontend đọc `authStrength` của `/api/v1/session` hiện chỉ là
   "oidc") — đề xuất bổ sung trường trạng thái MFA khi làm FRONTEND phase.

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: dòng IDENTITY-042 → TRIỂN KHAI DỞ DANG/THIẾU SÓT
  (code + test local pass; còn realm policy Keycloak + smoke staging).

## Đề xuất task kế tiếp

- Cấu hình realm Keycloak MFA (ops/infra) + smoke staging IDENTITY-042, hoặc sang CATALOG-017
  (approve/reject endpoint) để hoàn tất mặt "review" của policy đặc quyền.
