# Runbook — Deploy và cutover ASP.NET Identity + OpenIddict

> Runbook này được hoàn thiện dần bởi `IDENTITY-MIG-013` và `015`. Các lệnh có `AuthDbContext` chỉ chạy sau khi context/migration của `IDENTITY-MIG-002` đã merge. Không chạy production chỉ dựa trên tài liệu này nếu chưa có evidence staging cùng image digest.

Contract deployment cho issuer, endpoint, cookie, TTL và rollback window nằm tại [ADR-011](../adr/011-aspnet-identity-openiddict-auth-contract.md).

## 1. Điều kiện trước deploy

- `IDENTITY-MIG-001..014` đã merge và report evidence được liên kết.
- Working tree/image đúng commit; SBOM và vulnerability scan đạt gate.
- PostgreSQL backup đã tạo và restore-check thành công.
- Issuer HTTPS, redirect URI, audience và client permission đã review.
- Signing certificate, encryption certificate và Data Protection key store đã provision cho mọi replica.
- Email provider/sandbox, DNS và template confirm/reset đã kiểm tra.
- Keycloak vẫn hoạt động trong rollback window; không thu hồi secret trước cutover hoàn tất.
- On-call, rollback owner và product/support owner có mặt trong change window.

## 2. Biến cấu hình

| Biến | Yêu cầu |
|---|---|
| `ConnectionStrings__Postgres` | Secret manager; không dùng credential compose |
| `AuthServer__Issuer` | URL HTTPS public bất biến |
| `AuthServer__SigningCertificatePath/SecretRef` | Key production, đọc được bởi mọi replica |
| `AuthServer__EncryptionCertificatePath/SecretRef` | Khác signing certificate |
| `AuthServer__BffClientId` | `ticketing-bff` |
| `AuthServer__BffClientSecret` | Chỉ backend biết |
| `AuthServer__AllowedRedirectUris__0` | Required exact absolute HTTPS callback URL, e.g. `https://tickets.example/auth/callback`; replace the full Development list |
| `AuthServer__AllowedPostLogoutRedirectUris__0` | Optional exact absolute HTTPS end-session return URL; empty by default (BFF `POST /auth/logout` returns JSON, does not redirect) |
| `Frontend__BaseUrl` | Public SPA origin; anonymous authorize redirects here at `/auth?redirect=...` |
| `Auth__AllowedReturnUrls__0` | Allowlisted SPA origin used by BFF `returnUrl`; configure independently of protocol callback registrations |
| `AuthServer__AccessTokenMinutes` | `10` |
| `AuthServer__RefreshTokenDays` | `14` |
| `AuthServer__AuthorizationCodeMinutes` | `5` |
| `AuthServer__CookieMinutes` | `30` |
| `AuthServer__PrivilegedCookieMinutes` | `15` |
| `AuthServer__RollbackGraceDays` | `7` |
| `AuthServer__BearerMode` | Knob routing thật trong code (`SelectBearerScheme`): `Keycloak` \| `Dual` \| `OpenIddict` — dùng cho canary/cutover/rollback (biến cũ `Authentication__Provider` KHÔNG được code bind; không dùng) |
| `DataProtection__KeyPath/KeyStore` | Persistent/shared/encrypted |
| `AuthServer__PreviousSigningCertificatePath` | Optional — signing certificate cũ trong rotation window (MIG-013) |
| `AuthServer__PreviousSigningCertificatePassword` | Optional — password cert cũ (MIG-013) |
| `Identity__TokenCleanup__Enabled` | Cleanup token/authorization hết hạn (mặc định true) |
| `Identity__TokenCleanup__IntervalMinutes` | Chu kỳ cleanup (mặc định 60) |
| `Identity__TokenCleanup__BatchSize` | Batch delete (mặc định 500) |
| `Identity__RequireConfirmedEmail` | `true` ở production |

Startup production phải fail nếu issuer không HTTPS, key/certificate thiếu, redirect URI không exact hoặc Data Protection store không persistent/shared.

Callback list must be nonempty; both URI lists reject relative URLs, credentials, fragments and `*`. HTTP is allowed only in Development. No localhost URI is added by seed code: `appsettings.json` carries Development values. .NET configuration arrays merge by index: replacing only `__0` leaves old `__1`/`__2`; deploy a complete replacement configuration or override every existing index with the intended HTTPS callback (duplicate URIs collapse in the descriptor set). `Auth:AllowedReturnUrls` is not a protocol redirect allowlist.

Application registrations are created/updated by `Program.BootstrapPersistenceAsync` only with PostgreSQL and `Migrations:ApplyOnStartup=true`. With startup migrations disabled, apply the reviewed client registrations separately through the deployment process; changing settings alone does not update an existing database. Proxy `/auth` to the SPA (not `/auth/login`); proxy BFF `/auth/*` to backend. The configured issuer must independently route `/connect/*` and discovery to backend: the current frontend nginx file does not proxy `/connect/*`. Same-host cookie/CSRF routing remains required for the full browser flow.

## 3. Build và migration

```powershell
dotnet restore production/backend/src/Ticketing.Api/Ticketing.Api.csproj
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --no-restore
dotnet test production/tests/Ticketing.Api.Tests.csproj --no-build
```

Sinh SQL để review, không áp trực tiếp từ API replica:

```powershell
dotnet ef migrations script --idempotent `
  --project production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj `
  --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj `
  --context AuthDbContext
```

Migration production chạy một lần qua deployment job. Ghi checksum SQL, start/end time, DB target và result. Không dùng `EnsureCreated`.

## 4. Smoke trước canary

1. `/.well-known/openid-configuration` trả đúng issuer và endpoint HTTPS.
2. JWKS chứa active `kid`, không chứa private material.
3. Thiếu/sai PKCE, redirect URI, client hoặc scope bị từ chối.
4. Register response trung tính; confirm email; login tạo auth-server cookie rồi `ticketing_session`.
5. `/api/v1/session` không trả access/refresh token.
6. Refresh/logout/revoke hoạt động và logout xóa cả hai cookie.
7. TOTP/recovery code và admin `403/200` đúng bằng chứng MFA.
8. Bearer JWT đúng issuer/audience pass; Keycloak/OpenIddict/wrong issuer theo provider mode trả đúng.
9. CSRF/CORS negative smoke pass.
10. Hai replica đọc được cookie/token/key của nhau.

## 5. Import và reconciliation

Luôn chạy dry-run trước:

```text
export checksum
source user count
valid unique email count
mapped business user count
duplicate/invalid/missing count
planned insert/update/skip count
```

Nếu bất kỳ mismatch không có owner, dừng cutover. Write mode chạy batch nhỏ, idempotency key theo export checksum + user subject. Sau mỗi batch đối chiếu:

```text
auth.users count
public.users unchanged ID count
role/permission/org membership count
forced-reset email queued/sent/failed count
duplicate mapping count = 0
```

## 6. Canary

1. Deploy image đã qua staging, provider mode `Dual`.
2. Chỉ route nhóm canary nội bộ sang OpenIddict.
3. Quan sát ít nhất khoảng thời gian đã chốt trong ADR.
4. Theo dõi login success/failure, callback error, refresh/revoke, 401/403, MFA failure, email latency, DB locks, token cleanup backlog và key/JWKS error.
5. Không tăng traffic nếu metric thiếu hoặc reconciliation chưa hoàn tất.

Các threshold phải là số cụ thể trước change window; không dùng câu “cao bất thường” làm trigger.

## 7. Cutover

1. Freeze thay đổi account mapping/admin credential trong cửa sổ ngắn.
2. Backup + final reconciliation.
3. Chuyển frontend login và BFF client sang OpenIddict.
4. Chuyển provider mode từ `Dual` sang `OpenIddict` theo canary percentage.
5. Ngừng phát token Keycloak mới; vẫn giữ runtime rollback trong grace window 7 ngày theo ADR-011.
6. Queue forced-reset campaign theo batch; support theo dõi delivery/failure.
7. Ghi image digest, config revision, active `kid`, DB migration và timestamp cutover.

## 8. Trigger rollback

- Login/refresh failure vượt threshold ADR.
- Sai user mapping, duplicate account hoặc mất role/ownership.
- Issuer/JWKS/key không ổn định giữa replica.
- Privileged endpoint cho phép thiếu MFA hoặc chặn MFA hợp lệ.
- CSRF/CORS làm mutation hợp lệ thất bại diện rộng.
- Không thể reconcile dữ liệu sau một batch.

## 9. Rollback

1. Dừng tăng traffic/import/email batch.
2. Chuyển provider routing/login về Keycloak; không rollback bằng cách xóa bảng `auth`.
3. Giữ các user/password mới tạo; không tự động copy password về Keycloak.
4. Revoke session/token phát trong batch lỗi nếu cần; không làm mất audit.
5. Xác minh Keycloak login, callback, session, MFA và privileged endpoints.
6. Reconcile lại `auth.users`/`public.users`; tạo incident record.
7. Chỉ resume khi root cause có test tái lập và fix đã qua staging.

## 10. Decommission

Chỉ thực hiện sau grace window và khi không còn request/token/session Keycloak:

- Thu hồi Keycloak client secret và service account.
- Tắt container/service/dependency health check Keycloak.
- Xóa adapter/hard-coded endpoint/config runtime qua task `IDENTITY-MIG-016`.
- Giữ realm export/legacy subject theo retention hoặc archive có kiểm soát.
- Cập nhật ADR, inventory secret, disaster recovery và on-call runbook.

## 11. Evidence record

Mỗi lần staging/production phải lưu:

```text
environment + timestamp
commit/image digest
DB migration/checksum
provider mode + issuer
active signing kid
test/smoke command và sanitized output
metric snapshots
reconciliation counts
rollback result hoặc lý do không rollback
owner/approver
```

## 12. Checklist canary/cutover — IDENTITY-MIG-015 (repo-managed, điền khi chạy staging)

Checklist này là phần "deployment config/scripts được repo quản lý" của task 015. Mỗi bước ghi evidence (lệnh, output sanitized, kết quả) vào Evidence record §11. Bỏ trống = chưa chạy → KHÔNG được tính là pass.

1. **Preflight**: backup Postgres + restore-check; issuer HTTPS + signing/encryption + Data Protection shared volume đủ; `AuthServer:BearerMode=Dual`; email sandbox/sender sẵn sàng; Keycloak read-only còn hoạt động.
2. **Deploy image digest** lên staging; `GET /health/ready` = ready; JWKS chứa active kid; không key/secret trong log.
3. **Import dry-run**: file export đã che PII → `Identity:KeycloakImport:Mode=DryRun`; đối chiếu counts (source/valid/unique/mapped/duplicate/invalid/missing) = kế hoạch, mismatch = 0 → Write theo batch; reconcile `auth.users`/`public.users` counts + digest.
4. **Forced-reset campaign (batch)**: outbox reset queued/sent/failed có số liệu; (lưu ý: email sender/consumer `identity.*` hiện CHƯA có trong repo — gap MIG-005/012 — cần nối trước khi chạy campaign thật).
5. **Canary login group**: login → auth-server cookie → authorize/code + PKCE → callback → `ticketing_session`; session/JWKS/logout hoạt động; MFA TOTP/recovery & privileged `403/200` đúng.
6. **Smoke protocol**: code replay/refresh reuse/revoke fail đúng; issuer mix-up 401; token cũ key cũ valid tới TTL, token mới kid mới (xem key rotation 013).
7. **Two replica**: session/token/DP keys/cert dùng chung giữa replica; restart giữ session hợp lệ.
8. **Rollback drill thật trên staging**: chuyển `AuthServer:BearerMode=Keycloak`, confirm không duplicate/mất user; quay lại `Dual`; ghi rollback time trong budget.
9. **Threshold đo**: login success/failure, callback error, refresh/revoke, 401/403, MFA failure, email latency, DB locks, token cleanup backlog, JWKS/key age — ghi snapshot + alert rule đạt (xem report 013).
