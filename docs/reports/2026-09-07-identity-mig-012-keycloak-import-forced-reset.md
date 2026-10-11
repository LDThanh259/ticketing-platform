# Bàn giao IDENTITY-MIG-012 — Import user Keycloak và forced-reset campaign

- Ngày: 2026-09-07
- Branch: `identity-mig-012-keycloak-import-forced-reset`
- Commit base/head: `8c07167` (develop) → commit `feat(identity): add keycloak user import forced reset` trên branch này
- Trạng thái: DONE

## Contract và quyết định

- Trước: chưa có đường nào tạo `auth.users` cho user Keycloak legacy; forced reset chỉ là cột `password_reset_required` (chưa ai đặt/clear); email reset qua outbox chỉ sinh lẻ (forgot-password), không có campaign batch/dry-run.
- Sau:
  - Import file JSON versioned, **dry-run mặc định**, strict allowlist (reject field ngoài allowlist), checksum sha-256, phát hiện duplicate/invalid email/subject, thiếu/mismatch business user (theo `external_subject`) và xung đột email auth **TRƯỚC khi ghi**; bất kỳ mismatch → không ghi gì.
  - Write theo batch (mặc định 100), mỗi batch **một transaction**: upsert `auth.users` cùng UUID business user, KHÔNG tạo password (password_hash NULL), `password_reset_required=true`, giữ nguyên `public.users` role/membership/audit; queue event `identity.password_reset_requested` (outbox) có guard chống gửi trùng (pending 7 ngày); audit đồng transaction.
  - **Idempotent rerun**: chạy lại cùng file → skip user đã có state khớp & đang pending; user đã reset xong không bị làm phiền; không gửi email trùng.
  - `AccountService.ResetPasswordAsync` (bản Postgres) giờ **clear `password_reset_required`** khi reset thành công → kết thúc campaign đúng vòng đời.
  - Trigger: hosted worker một lần, chỉ đăng ký khi config `Identity:KeycloakImport:FilePath` được set (nhánh Postgres); `Mode=DryRun` (mặc định) hoặc `Write`.
- Input format (contract mới do task này chốt, cho runbook 015/016 dùng):

```json
{
  "format": "keycloak-user-export",
  "version": 1,
  "exportedAt": "2026-09-07T00:00:00Z",
  "users": [
    { "subject": "<keycloak-sub>", "username": "…", "email": "user@example.com", "emailVerified": true, "enabled": true, "createdAt": "…" }
  ]
}
```
  Không có password/credential/role/permission trong file (RBAC business giữ nguyên ở DB, không import).
- Security/data boundary: file không chứa PII thừa/credential; lỗi parser/validator không echo email thô (redact); log chỉ count/checksum; reconcile chỉ count + md5 digest (không PII).

## Dependency đã xác minh

- Dependency MIG-002/005/006 đã merge (schema `auth.users` có `legacy_keycloak_subject` unique filter + `password_reset_required` default true; outbox pattern `AccountService.cs:348-384`; audit `WriteInTransactionAsync`; token provider 24h).
- Không cần migration EF mới (mọi trạng thái idempotent đã có sẵn; dedupe email dùng SELECT outbox trong cùng transaction).
- Xác nhận gap: **không có consumer/email-sender** nào xử lý `identity.*` outbox events (repo hiện tại) — import đi theo đúng pattern sẵn có (ghi outbox row); email delivery là hạ tầng Notification riêng, theo dõi ở rủi ro.

## File đã đổi

| File | Thay đổi | Lý do |
|---|---|---|
| `Application/Import/KeycloakUserImportContracts.cs` | thêm | Format/parser strict + checksum + DTO |
| `Application/Import/KeycloakUserImportAbstractions.cs` | thêm | Store/reset-token generator interface, snapshot/action/report/reconcile records |
| `Application/Import/KeycloakUserImportService.cs` | thêm | Orchestrator dry-run/write/rerun, plan & block trước write, batch + reconcile |
| `Infrastructure/Import/PostgresKeycloakUserImportStore.cs` | thêm | SQL Postgres: snapshot, upsert auth.users + outbox reset + audit trong 1 transaction/batch, reconcile |
| `Infrastructure/Import/UserManagerKeycloakResetTokenGenerator.cs` | thêm | Sinh DataProtection reset token khớp security stamp lưu DB |
| `Infrastructure/Import/KeycloakImportWorker.cs` | thêm | Chạy một lần khi config FilePath set |
| `KeycloakImportOptions.cs` | thêm | Config `Identity:KeycloakImport` (FilePath, Mode, BatchSize) |
| `IdentityModuleExtensions.cs` | đăng ký import (nhánh Postgres) + worker gated | DI |
| `Application/AccountService.cs` | ResetPasswordAsync clear `password_reset_required` (Postgres) | Vòng đời forced reset |
| `tests/KeycloakUserImportTests.cs` | thêm | 12 tests |

## Migration/SQL

- Không có migration EF mới (SQL upsert trong store được review; bảng/cột khớp `AuthDbContext` schema `auth` và outbox/audit public).
- Chạy thật trên PostgreSQL là **gated run** (xem Rủi ro 2) — empty-DB + upgrade chưa thực thi trong môi trường này.

## Test evidence

```text
dotnet build production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj --nologo -v q   → Build succeeded, 0 warn, 0 err
dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q
  → Passed: 261 / 261 (gồm 12 test mới KeycloakUserImportTests + regression AccountRegistration…)
```
Các case mới: parser allowlist/version/invalid email không echo PII; checksum ổn định; dry-run không ghi; write insert+queue; **rerun idempotent không gửi trùng**; user đã reset không bị làm phiền; missing business user dừng trước write; duplicate email file dừng; email mismatch dừng; **partial failure** giữa batch → report lỗi + rerun hoàn tất phần còn lại không trùng email.

## Negative evidence

- File chứa field ngoài allowlist / version sai / email sai → reject toàn file trước khi đụng DB.
- Duplicate subject/email trong file, thiếu business user (`external_subject`), email lệch business user, auth email bị user khác chiếm → Write mode không ghi gì (count báo rõ).
- Không import password hash; password_hash luôn NULL; không tạo password đăng nhập được.
- Không log/echo email/PII trong lỗi hay reconcile; chỉ count + subject redacted + checksum/digest.

## Observability

- Worker log một dòng tóm tắt (mode, counts, checksum) — không secret/PII; failure giữa batch log lỗi kèm applied/queued.

## Rủi ro còn lại

1. Email delivery: không consumer xử lý `identity.password_reset_requested` (repo chưa có sender). Import chỉ queue đúng outbox pattern sẵn có; cần nối Notification/email + dựng link `/auth/reset-password?userId&token` (MIG-011) trước khi chạy campaign production.
2. Postgres-gated integration (empty-DB/upgrade + dry-run/write trên DB thật) chưa chạy trong môi trường này; SQL đã review theo schema; nên chạy sớm trước gate MIG-014 (có env `TICKETING_TEST_DB`).
3. Quyết định blocking: user business có sẵn nhưng email bị `auth.users` khác chiếm (vd trùng với tài khoản đăng ký local) → dừng cần owner; chưa có chính sách tự merge.
4. Token reset TTL hiện dùng provider 24h (mặc định repo), ADR ghi 60 phút — ngoài phạm vi, cần chỉnh config khi có owner.
5. In-memory branch không có import (chỉ Postgres); `ResetPasswordRequired` clearing được thêm cho bản Postgres — nhánh in-memory không có state tương đương (không ảnh hưởng vì import không chạy in-memory).

## Rollback

1. Import là upsert idempotent — chạy lại dry-run trước, không xóa row khi rollback (rollback = không gửi thêm email + xóa outbox pending nếu cần, giữ `auth.users`).
2. User nhập rồi không đặt được password vẫn an toàn: không có password đăng nhập được tới khi reset.
3. Không đụng Keycloak/runtime (chỉ đọc export file do vận hành cung cấp).

## Cách chạy (evidence/ops)

```text
# Export JSON theo format ở trên → đặt file, rồi chạy dry-run trước:
Identity__KeycloakImport__FilePath=/path/users.json
Identity__KeycloakImport__Mode=DryRun        # mặc định
# Xem report (counts + checksum) → chuyển Write khi sạch:
Identity__KeycloakImport__Mode=Write
Identity__KeycloakImport__BatchSize=100
```

## Task kế tiếp

- IDENTITY-MIG-013 — Production keys/cleanup/observability: ready (dependency 003). Không phụ thuộc 012; có thể chạy song song sau khi 012 merge.
