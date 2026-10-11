# Prompt và bàn giao cho agent — Identity migration

## 1. Cách dùng

Chọn một task trong [05-migration-work-packages.md](05-migration-work-packages.md), thay các placeholder trong prompt dưới đây và giao đúng một task cho một agent. Không giao cả migration cho một agent/PR.

Contract authentication đích đã chốt tại [ADR-011](../adr/011-aspnet-identity-openiddict-auth-contract.md). Agent `IDENTITY-MIG-002..016` phải dùng ADR này làm nguồn quyết định cho issuer, endpoint, grant, cookie, TTL, canonical user ID, forced reset, TOTP MVP, error code và rollback window.

## 1A. Master prompt — giao một agent triển khai toàn bộ migration

Prompt dưới đây dùng khi muốn một agent điều phối và triển khai toàn bộ migration. Agent phải thực hiện tuần tự theo wave, tạo checkpoint/report sau mỗi gate và không tự coi việc compile là hoàn thành migration.

```text
Bạn là agent chịu trách nhiệm triển khai đầy đủ migration Identity của ticketing-platform:
Keycloak → ASP.NET Core Identity + OpenIddict, với custom React UI, BFF session,
RBAC/permission hiện tại và rollback an toàn.

MỤC TIÊU CUỐI
- Custom UI có register, email confirmation, login, forgot/reset/change password,
  TOTP + recovery code và step-up MFA.
- OpenIddict phát hành OAuth/OIDC chuẩn: discovery, JWKS, authorization code + PKCE,
  refresh token và client credentials.
- Browser không nhận access/refresh token; browser tiếp tục dùng opaque
  ticketing_session. Machine client dùng Bearer JWT.
- Giữ nguyên public.users.id, role/permission/org membership, audit, guest session,
  CSRF contract và các API nghiệp vụ.
- Có import user Keycloak + forced password reset, dual-provider window, canary,
  rollback và chỉ decommission Keycloak sau grace window.

TÀI LIỆU BẮT BUỘC ĐỌC TRƯỚC KHI SỬA
1. docs/README.md
2. docs/00-tong-quan/ke-hoach-trien-khai-toan-project.md
3. docs/00-tong-quan/goi-viec.md (WP-IDENTITY-MIG)
4. docs/module-identity/01-nghiep-vu.md
5. docs/module-identity/02-ky-thuat.md
6. docs/module-identity/03-trien-khai.md
7. docs/module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md
8. docs/module-identity/05-migration-work-packages.md
9. docs/module-identity/06-migration-deployment-runbook.md
10. docs/security/authentication-authorization.md và docs/security/threat-model.md
11. docs/adr/001-spa-first.md và docs/adr/002-bff-authentication.md
12. Source trong production/backend/src/Modules/Ticketing.Identity,
    production/backend/src/Ticketing.Api, production/backend/src/Ticketing.Infrastructure,
    production/frontend/src/auth và production/frontend/src/shared.

NGUYÊN TẮC KHÔNG ĐƯỢC VI PHẠM
- Đọc source và caller/callee trước khi thiết kế; không giả định tài liệu cũ đúng hơn source.
- Entry point production là production/backend/src/Ticketing.Api/Program.cs.
  Không sửa production/backend/Program.cs legacy trừ khi có task riêng được phê duyệt.
- Không dùng hoặc tạo password plaintext; không tự viết password hash, OAuth, JWT, JWKS,
  TOTP crypto hoặc WebAuthn crypto.
- Không dùng token proprietary của MapIdentityApi làm bearer token hệ thống.
- Không lưu access_token/refresh_token vào localStorage/sessionStorage hoặc trả chúng cho browser.
- Không đưa role/permission nghiệp vụ sang ASP.NET Identity làm nguồn quyết định thay cho
  Ticketing.Identity RBAC.
- Không bật implicit grant hoặc resource-owner password grant.
- Không bật WebAuthn/passkey trong migration này; MVP MFA là TOTP + recovery code.
- Không xóa Keycloak, realm export, mapper, adapter, secret hoặc config fallback trước task
  IDENTITY-MIG-016.
- Không chạy destructive DB command, không reset/drop database, không xóa working-tree changes.
- Không log password, reset token, OTP, recovery code, access/refresh token, private key hoặc
  PII không cần thiết.
- Nếu thiếu dependency, secret, certificate, quyết định ADR hoặc environment thật: ghi BLOCKED
  và báo rõ; không tạo mock production giả để đánh dấu Done.

QUY TRÌNH BRANCH/WORKTREE
- Xác nhận working tree sạch, ghi commit base từ develop.
- Tạo branch/worktree riêng; không làm trực tiếp trên develop.
- Thực hiện từng wave theo ID, merge/rebase dependency trước task kế tiếp.
- Không gộp nhiều ID vào một commit/PR nếu làm mất khả năng rollback hoặc review ownership.
- Sau mỗi task tạo report docs/reports/YYYY-MM-DD-identity-mig-NNN-<slug>.md.

THỨ TỰ BẮT BUỘC
Wave 0: IDENTITY-MIG-001 — ADR/contract/TTL/grant/cookie/user mapping.
Wave 1: IDENTITY-MIG-002 — AuthDbContext schema auth, ApplicationUser<Guid>, migration.
Wave 2: IDENTITY-MIG-003 — OpenIddict server/discovery/JWKS/seed/PKCE; rồi 004 dual issuer.
Wave 3: IDENTITY-MIG-005 — register/email confirmation; 006 password reset/lockout;
        007 custom login + authorize flow; 013 keys/rotation/cleanup/observability.
Wave 4: IDENTITY-MIG-008 — BFF session; 009 TOTP/MFA; 010 CSRF/CORS/rate limit;
        011 custom frontend.
Wave 5: IDENTITY-MIG-012 — import/reconcile/forced reset; 014 full regression gate.
Wave 6: IDENTITY-MIG-015 — staging canary + rollback drill.
Wave 7: IDENTITY-MIG-016 — production cutover + decommission Keycloak.

Mỗi task phải tuân theo task card tương ứng trong 05-migration-work-packages.md.
Không nhảy task sau khi acceptance của task trước chưa pass.

YÊU CẦU IMPLEMENTATION
1. Tạo AuthDbContext riêng, không đụng context nghiệp vụ hiện tại; dùng schema auth.
   Giữ public.users.id làm canonical UUID và auth.users.id cùng UUID.
2. Đổi tên Ticketing.Identity.IdentityOptions thành TicketingIdentityOptions hoặc dùng
   namespace đầy đủ để không xung đột Microsoft.AspNetCore.Identity.IdentityOptions.
3. OpenIddict client ticketing-bff là confidential, authorization code + PKCE; machine clients
   dùng client credentials. Redirect URI phải exact và issuer production phải HTTPS bất biến.
4. Browser flow: /auth/login → /connect/authorize → custom React login → auth-server cookie
   → authorization code → /auth/callback → ticketing_session. Token không về React.
5. Account lifecycle phải anti-enumeration, rate limited, email confirmed ở production,
   security stamp/revoke session sau đổi/reset password.
6. TOTP setup chỉ enable sau confirm code; recovery codes trả đúng một lần; MFA challenge
   opaque, single-use, TTL ngắn; privileged policy fail-closed.
7. CSRF không được exempt rộng /auth*: callback/backchannel chỉ exempt có chủ đích; register,
   login, logout, reset và MFA mutation phải kiểm Origin/Referer + XSRF token.
8. BFF refresh/revoke/logout, session auth_strength, claim destination, issuer validation,
   RBAC/permission và role compatibility phải được regression test.
9. Key material và Data Protection key ring phải persistent/shared giữa replicas; rotation
   overlap phải giữ token cũ hợp lệ tới hết TTL; thiếu production key phải fail startup.
10. Import Keycloak phải dry-run trước, idempotent, reject duplicate/mismatch trước write,
    không import password hash trực tiếp; forced reset qua outbox/email batch.

TEST VÀ EVIDENCE BẮT BUỘC
- Mỗi task: build/test command + kết quả, negative cases, migration SQL nếu có, sanitized
  request/response, log/metric/health evidence và rollback.
- Security tests: wrong issuer/audience/signature/expiry/kid, PKCE mismatch/replay,
  open redirect, account enumeration, duplicate registration, reset replay, MFA replay,
  CSRF mismatch/evil origin, token exposure và session revoke.
- Integration phải dùng PostgreSQL thật khi task đụng migration/token store/transaction.
- Chạy frontend typecheck/test/build khi task frontend thay đổi.
- Chạy full regression gate ở IDENTITY-MIG-014 trước staging.
- Không gọi một test skip/early-return là pass; ghi rõ environment blocker.

MIGRATION/DEPLOYMENT SAFETY
- Sinh SQL idempotent, review trước apply; không EnsureCreated.
- Backup + restore-check trước import/cutover.
- Canary trước full traffic; threshold rollback phải là số cụ thể trong ADR.
- Rollback bằng provider routing/feature flag, không drop bảng auth và không xóa audit.
- Giữ Keycloak read-only trong rollback grace window; decommission chỉ ở MIG-016.

ĐIỀU KIỆN KẾT THÚC
- Chỉ báo COMPLETE khi acceptance của cả 16 task pass và có reports/evidence liên kết.
- Nếu hết thời gian/budget hoặc blocked: báo PARTIAL/BLOCKED, task ID đang dừng, nguyên nhân,
  dữ liệu đã đổi, rollback an toàn và next action. Không che giấu trạng thái bằng cách tắt feature.
- Báo cáo cuối phải liệt kê: commit/image digest, schema/migration checksum, issuer/kid,
  test summary, reconciliation counts, canary metrics, rollback drill và secret/dependency
  đã thu hồi.

Bắt đầu bằng việc chỉ đọc và lập checklist dependency + commit base. Sau đó triển khai
IDENTITY-MIG-001, dừng ở gate của task và bàn giao evidence trước khi đi tiếp.
```

## 2. Prompt chuẩn

```text
Triển khai [IDENTITY-MIG-NNN — TÊN TASK] cho ticketing-platform.

Base và phạm vi:
- Branch tích hợp: develop. Kiểm tra working tree sạch và ghi commit base trước khi tạo branch task.
- Chỉ triển khai task ID này; không làm trước dependency hoặc decommission Keycloak.
- Entry point production: production/backend/src/Ticketing.Api/Program.cs; không sửa production/backend/Program.cs legacy.
- File ownership và ngoài phạm vi lấy đúng từ task card.

Đọc bắt buộc trước khi sửa:
- docs/README.md
- docs/module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md
- docs/module-identity/05-migration-work-packages.md#[TASK-ANCHOR]
- docs/module-identity/06-migration-deployment-runbook.md nếu có migration/config/deploy
- docs/adr/001-spa-first.md và docs/adr/002-bff-authentication.md
- docs/security/authentication-authorization.md và docs/security/threat-model.md
- source/caller/callee được dẫn trong task card

Yêu cầu thực hiện:
1. Xác nhận dependency đã có trong base; nếu thiếu thì dừng, không scaffold giả.
2. Ghi contract hiện tại, contract sau task, data/security boundary và file tối thiểu cần sửa.
3. Implement bằng ASP.NET Core Identity/OpenIddict API chuẩn; không tự viết password hash, OAuth/JWT/JWKS hoặc MFA cryptography.
4. Không đưa access/refresh token vào browser Web Storage/response BFF/log.
5. Thêm negative tests cho mọi trust boundary; migration phải có empty-DB + upgrade evidence.
6. Chạy build/test phù hợp; không báo Done nếu chỉ compile hoặc chỉ test happy path.
7. Không xóa Keycloak/runtime fallback ngoài IDENTITY-MIG-016.
8. Cập nhật OpenAPI/config/docs khi behavior thay đổi.

Bàn giao bắt buộc:
- Tạo docs/reports/YYYY-MM-DD-identity-mig-NNN-[slug].md theo mẫu bên dưới.
- Báo commit base/head, file đổi, migration SQL, test command/result, request/response đã che secret, risk, rollback và task kế tiếp.
- Chỉ kết luận task hoàn thành khi acceptance trong task card pass.
```

## 3. Mẫu báo cáo task

```markdown
# Bàn giao IDENTITY-MIG-NNN — Tên task

- Ngày:
- Branch:
- Commit base/head:
- Trạng thái: DONE / PARTIAL / BLOCKED

## Contract và quyết định

- Trước:
- Sau:
- Security/data boundary:
- Quyết định không làm:

## Dependency đã xác minh

- Task/commit dependency:
- Config/secret/dependency runtime:

## File đã đổi

| File | Thay đổi | Lý do |
|---|---|---|

## Migration/SQL

- Context/migration:
- SQL review:
- Empty DB:
- Upgrade DB:
- Roll-forward/rollback:

## Test evidence

```text
<command>
<sanitized result>
```

## Negative evidence

- Case:
- Expected/actual status:
- Không lộ secret/PII:

## Observability

- Log/metric/health:

## Rủi ro còn lại

1. ...

## Rollback

1. ...

## Task kế tiếp

- IDENTITY-MIG-NNN — lý do đã ready/chưa ready.
```

## 4. Checklist reviewer

- Task không vượt file ownership hoặc làm hộ task sau.
- Dependency đúng commit và không dựa code chưa merge.
- Không có custom crypto/password/token protocol.
- Account/user transaction không tạo orphan/duplicate.
- Claims có nguồn server và destination allowlist.
- Cookie, CSRF, CORS, rate limit và redirect validation đúng contract.
- Test có negative case và chạy trên dependency thật khi cần.
- Migration SQL/rollback được đọc, không chỉ auto-generate.
- Log/report không chứa credential/token/OTP/recovery/PII thừa.
- Báo cáo không đánh dấu production-ready khi chưa qua `IDENTITY-MIG-015/016`.

## 5. Quy tắc phối hợp nhiều agent

- Agent task sau chỉ bắt đầu từ commit dependency đã merge, không cherry-pick chọn lọc một nửa nền tảng.
- Nếu hai task chạm `IdentityModuleExtensions.cs` hoặc `Program.cs`, merge/rebase tuần tự theo wave.
- Frontend có thể làm với mock contract sau `005`–`010` chốt contract; E2E chỉ được đóng sau backend merge.
- Agent test gate `014` không tự hợp thức hóa failure; lỗi migration phải trả về task sở hữu root cause.
- Agent cutover `015/016` không tự tạo secret/certificate production; owner vận hành cung cấp qua approved secret store.
