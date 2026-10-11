# Bàn giao IDENTITY-MIG-002 — AuthDbContext và schema ASP.NET Identity/OpenIddict

- Ngày: 2026-09-06
- Branch: `identity-mig-002-auth-dbcontext`
- Commit base/head: `b367b67bf66daee9f8c9b572ee9ca4a353331e79` / working tree, chưa commit
- Trạng thái: DONE

## Contract và quyết định

- Trước: Identity module chỉ có `IdentityDbContext` nghiệp vụ trong `public` schema; auth/session hiện tại vẫn dựa Keycloak và class `Ticketing.Identity.IdentityOptions` trùng tên với `Microsoft.AspNetCore.Identity.IdentityOptions`.
- Sau: thêm `AuthDbContext` riêng trong schema `auth`, `ApplicationUser<Guid>`, `ApplicationRole`, ASP.NET Identity tables và OpenIddict EF stores. `auth.users.id` là UUID canonical để dùng cùng `public.users.id` theo ADR-011.
- Security/data boundary: chưa bật issuer mới, chưa đổi login/token runtime. Credential tables nằm riêng trong `auth`; RBAC nghiệp vụ vẫn ở `public` tables hiện tại. `legacy_keycloak_subject` và `normalized_email` unique nullable để import/reconcile an toàn.
- Quyết định không làm: không thêm register/login UI, không seed OpenIddict client, không bật OpenIddict server/validation, không xóa Keycloak config, không copy/import password hash.

## Dependency đã xác minh

- Task/commit dependency: `IDENTITY-MIG-001` đã merge vào `develop` tại `b367b67bf66daee9f8c9b572ee9ca4a353331e79`.
- Contract: [ADR-011](../adr/011-aspnet-identity-openiddict-auth-contract.md).
- Runtime package: `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 9.0.0, `OpenIddict.EntityFrameworkCore` 5.4.0, EF/Npgsql 9.0.3.
- Lưu ý working tree: `poC/MapEditor` có thay đổi sẵn ngoài phạm vi và không bị sửa.

## File đã đổi

| File | Thay đổi | Lý do |
|---|---|---|
| `production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj` | Thêm package ASP.NET Identity EF Core và OpenIddict EF Core | Dependency chuẩn cho AuthDbContext/OpenIddict stores |
| `production/backend/src/Modules/Ticketing.Identity/TicketingIdentityOptions.cs` | Đổi tên từ `IdentityOptions` | Tránh xung đột `Microsoft.AspNetCore.Identity.IdentityOptions` |
| `production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs` | Đăng ký `AuthDbContext` khi có Postgres; giữ issuer hiện tại chưa đổi | Task 002 chỉ thêm schema/context, chưa bật issuer mới |
| `production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/*` | Thêm `ApplicationUser`, `ApplicationRole`, `AuthDbContext`, factory và migration | Schema auth + design-time EF |
| `production/tests/AuthDbContextModelTests.cs` | Test metadata schema, UUID key, unique normalized email/legacy subject, OpenIddict table names | Negative/contract check tối thiểu cho boundary DB |
| `production/tests/*`, Identity infrastructure refs | Cập nhật tên options mới | Compile sau rename |
| `docs/module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md` | Ghi tên options cũ ở dạng lịch sử | Tài liệu phản ánh MIG-002 đã rename |

## Migration/SQL

- Context/migration: `AuthDbContext`, migration `20260906110756_InitialAuthSchema`.
- SQL review: sinh idempotent SQL bằng `dotnet ef migrations script --idempotent --no-build ... --context AuthDbContext`; SQL tạo schema `auth`, `auth.users`, Identity tables và OpenIddict tables. Index đã review gồm `auth_users_normalized_email_uq` và `auth_users_legacy_keycloak_subject_uq`.
- Empty DB:

```text
$env:IDENTITY_AUTH_DB='Host=localhost;Port=5433;Database=ticketing_dev;Username=postgres;Password=postgres'
dotnet ef database update --no-build --project production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context AuthDbContext
Applying migration '20260906110756_InitialAuthSchema'.
Done.
```

- Upgrade DB/rerun:

```text
dotnet ef database update --no-build ... --context AuthDbContext
No migrations were applied. The database is already up to date.
Done.
```

- PostgreSQL evidence:

```text
auth.openiddict_applications
auth.openiddict_authorizations
auth.openiddict_scopes
auth.openiddict_tokens
auth.role_claims
auth.roles
auth.user_claims
auth.user_logins
auth.user_roles
auth.user_tokens
auth.users

auth_users_legacy_keycloak_subject_uq
auth_users_normalized_email_uq
```

- Roll-forward/rollback: Forward migration only creates schema/tables/indexes in `auth`. Down drops only `auth` tables created by this context; no `public` business table is touched.

## Test evidence

```text
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q
Build succeeded. 0 Warning(s) 0 Error(s)
```

```text
dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --no-build --filter "FullyQualifiedName~AuthDbContextModelTests" -v minimal
Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6
```

```text
$env:ConnectionStrings__Postgres='Host=localhost;Port=5433;Database=ticketing_dev;Username=postgres;Password=postgres;Include Error Detail=true'
dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --no-build -v q
Passed! - Failed: 0, Passed: 211, Skipped: 0, Total: 211
```

## Negative evidence

- Case: duplicate normalized email mapping could create two credential rows for one email variant.
- Expected/actual status: Expected unique nullable `auth.users.normalized_email`; actual model and SQL create `auth_users_normalized_email_uq` with filter `normalized_email IS NOT NULL`.
- Case: duplicate legacy Keycloak subject could map one external account to multiple auth users.
- Expected/actual status: Expected unique nullable legacy subject; actual model and SQL create `auth_users_legacy_keycloak_subject_uq`.
- Không lộ secret/PII: Report dùng local compose credential mẫu; không chứa token/password user thật, client secret, OTP hoặc recovery code.

## Observability

- Log/metric/health: chưa đổi runtime observability trong task này. `IDENTITY-MIG-003/013` sẽ thêm issuer/key/health/cleanup metrics theo ADR-011.

## Rủi ro còn lại

1. OpenIddict store columns vẫn dùng naming mặc định PascalCase do package model; task 003 nên giữ nguyên nếu không có nhu cầu vận hành trực tiếp, vì đổi sâu model package tăng rủi ro.
2. Bootstrap startup hiện chỉ auto-migrate `IdentityDbContext`; `AuthDbContext` migration được chạy bằng deployment job theo runbook. Nếu muốn `Migrations:ApplyOnStartup` migrate cả AuthDbContext, làm ở task deploy/runtime riêng.
3. Docker Postgres test container `ticketing-postgres` đã được dùng cho evidence và đã stop sau khi chạy xong.

## Rollback

1. Revert commit của task này trước khi apply DB.
2. Nếu đã apply migration ở môi trường dev/staging, chạy Down migration chỉ cho `AuthDbContext` hoặc drop các bảng `auth.*` mới tạo sau khi xác nhận chưa có user/token production.
3. Không rollback bằng cách xóa `public.users`, sessions, audit, role/permission hoặc Keycloak config.

## Task kế tiếp

- `IDENTITY-MIG-003 — OpenIddict server foundation` ready sau khi commit/merge MIG-002: cấu hình issuer/discovery/JWKS, seed `ticketing-bff`, PKCE và client credentials theo ADR-011.
