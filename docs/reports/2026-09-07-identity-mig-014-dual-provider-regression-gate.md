# Bàn giao IDENTITY-MIG-014 — Dual-provider integration và regression gate

- Ngày: 2026-09-07
- Branch: `identity-mig-014-regression-gate`
- Commit base/head: `63a0f7e` (develop) → commit `test(identity): add mig-014 regression gate harness and evidence` trên branch này
- Trạng thái: DONE (subset chạy được trong môi trường hiện tại — KHÔNG chạy PG thật/2 replica; các hạng mục đó là gated + evidence staging, xem §Rủi ro)

## Phạm vi gate

Theo card `IDENTITY-MIG-014` (05 §252-266): gate tái lập được cho Keycloak legacy + OpenIddict mới, PostgreSQL thật và hai replica. Môi trường hiện tại (session) không có PostgreSQL/docker để chạy E2E token store thật → gate được chia:
- **A. Matrix chạy được ngay (in-memory, không PG)** — thực thi & pass 100%.
- **B. Gated (PG thật + 2 replica + OpenIddict protocol E2E)** — lệnh + điều kiện ghi rõ, chạy ở staging trước MIG-015 (đúng wave: 014 evidence → 015 canary).

## Evidence chạy trong môi trường này (sanitized)

```text
# Full suite (không cần Postgres — InMemory identity)
dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q
  → Passed! - Failed: 0, Passed: 264, Skipped: 0, Total: 264, Duration: 18s

# Matrix nhóm (mỗi nhóm một filter)
OIDC/issuer/keys  (BearerDualIssuer + AuthServerKeyRotation + OpenIddictServerFoundation)
  → Passed: 17 / 17
CSRF/CORS/rate-limit/problem (CsrfMiddleware + RateLimit + ProblemDetailsContract)
  → Passed: 25 / 25
account/MFA/session lifecycle (MfaPrivilegedPolicy + AccountRegistration + SessionLifecycle)
  → Passed: 27 / 27
RBAC/org/audit/admin (RbacService + OrgAuthorization + AdminApi + AuditLog)
  → Passed: 40 / 40
import/schema/migration/cutover (KeycloakUserImport + AuthDbContextModel + MigrationCutover + IdentitySchema)
  → Passed: 23 / 23
```
Harness lặp lại: `production/tests/run-identity-gate.ps1` (chạy full suite + 5 nhóm trên; evidence vào `%TEMP%\ticketing-identity-gate\`).

## Mapping coverage (bắt buộc của card)

### 1. Test matrix tài liệu 04 §12 (positive/negative)
| Nhóm | File test (evidence) |
|---|---|
| Register/email | `AccountRegistrationTests.cs` (duplicate/case-variant/concurrent, confirm single-use/replay, resend/forgot neutral) |
| Login | `AccountRegistrationTests.cs`, `MfaPrivilegedPolicyTests.cs`, `RateLimitTests.cs` (401/LoginFailed, lockout semantics qua lock, 429) |
| MFA | `MfaPrivilegedPolicyTests.cs`, `AccountRegistrationTests.cs` (recovery one-time, disable/regenerate cần strong, 403 fail-closed) |
| OIDC | `OpenIddictServerFoundationTests.cs` (discovery, JWKS, PKCE bắt buộc, password grant reject, seed least-privilege), key rotation: `AuthServerKeyRotationTests.cs` |
| JWT/issuer | `BearerDualIssuerTests.cs` (issuer/audience/signature/expiry, single-issuer modes, claim normalization không union) |
| Session | `SessionLifecycleTests.cs`, `SessionServiceLifecycleTests.cs`, `SessionServiceTests.cs`, `SessionServiceIntrospectionTests.cs` (guest→user, refresh, revoke, logout idempotent, introspection) |
| Authorization/RBAC | `RbacServiceTests.cs`, `OrgAuthorizationTests.cs`, `AdminApiTests.cs`, `AdminUserServiceTests.cs`, `AuditLogTests.cs` |
| CSRF/CORS | `CsrfMiddlewareTests.cs` (missing/mismatch/evil origin/preflight/form POST/exempt callback/logout không exempt) |
| Migration | `KeycloakUserImportTests.cs` (dry-run/write/rerun/mismatch), `MigrationCutoverTests.cs` (invalidate legacy exactly-once), `IdentitySchemaTests.cs`, `AuthDbContextModelTests.cs` |

### 2. Characterization 401/403/session/RBAC/org/MFA/CSRF
- 401/403 semantics: `MfaPrivilegedPolicyTests` (anonymous 401; no-MFA 403 code 1003; bearer giả 401), `ProblemDetailsContractTests` (problem+json code/correlationId), `CsrfMiddlewareTests`.
- Session/RBAC/org/audit: nhóm "RBAC/org/audit/admin" + session group ở trên — 0 failure.
- Kết luận: **không failure chưa phân loại** trong toàn bộ matrix A (264/264).

### 3. Authorization code/refresh replay, revoke, issuer mix-up, key rotation
- Issuer mix-up + key rotation: `BearerDualIssuerTests.cs` + `AuthServerKeyRotationTests.cs` (đã pass).
- Authorization code replay / refresh token reuse / OIDC token revocation + machine client: **không thể chạy trong-memory** — OpenIddict token store là EF (schema `auth`) chỉ ở nhánh Postgres. → **GATED (B)**: lệnh & evidence ở staging trước MIG-015; vui lòng dùng DB thật có migration `auth` + chạy các test E2E protocol (bổ sung trong gate staging).

### 4. Import/reconciliation trên snapshot đã che PII
- Import/reconcile logic (dry-run/write/rerun/partial failure, mismatch dừng): `KeycloakUserImportTests.cs` (pass).
- Import WRITE trên PostgreSQL thật + snapshot đã che PII (cần export file do vận hành cung cấp): **GATED (B)** — lệnh theo report 012 (`Identity:KeycloakImport`, DryRun rồi Write) + DB thật.

### 5. Command/commit/evidence
- Lệnh: ở trên + `run-identity-gate.ps1`. Commit evidence các package: report 001→013 trong `docs/reports/` (liệt kê bên dưới).

## Evidence liên kết

- Báo cáo từng task đã merge: `docs/reports/2026-09-06-identity-mig-001..009-*.md`, `2026-09-07-identity-mig-010-*, 011-*, 012-*, 013-*`.
- ADR/contract: `docs/adr/011-aspnet-identity-openiddict-auth-contract.md`, `docs/module-identity/04-…`, `05-…`, `06-…`.

## Negative evidence & phân loại Sev

- Không failure chưa phân loại trong matrix A (0 fail / 264 tests).
- Sev0/1 (mất khả năng auth, lộ token/secret, sai mapping): **không có bằng chứng mở** trong code-level matrix; các hạng mục E2E (code replay/refresh reuse/revocation) chỉ được đóng sau khi chạy gated (B) — chưa tuyên bố production-ready (chỉ MIG-016 được kết luận).

## Rủi ro còn lại

1. **GATED (B)** — chưa chạy trong môi trường này: PostgreSQL thật (import write/reconcile, token cleanup prune, OpenIddict store), hai replica (Data Protection + cert rotation + session cross-replica), E2E authorization-code replay / refresh reuse / revocation, và canary. Owner: staging run theo `06-migration-deployment-runbook.md` trước MIG-015; cần `TICKETING_TEST_DB` (pattern `OutboxLeaseTests`) + snapshot PII đã che.
2. WebAuthn/social/SSO phụ trợ ngoài phạm vi (đã ghi 05 §ngoài phạm vi MIG-011).
3. TTL token hiện theo default OpenIddict chưa khớp ADR-011 (access 10', refresh 14d) — nếu muốn chốt phải set lifetime trong AddServer (task cấu hình/runbook, không nằm trong thay đổi code của gate này).

## Rollback

- Gate không đổi production code → rollback không áp dụng; mọi thay đổi production trong các package trước đã có rollback riêng (routing issuer/flags, không drop `auth`).

## Task kế tiếp

- IDENTITY-MIG-015 — Staging canary, cutover và rollback drill: sẵn sàng sau gate này; cần hoàn tất các hạng mục GATED (B) ở staging và checklist runbook `06` trước khi chuyển issuer.
