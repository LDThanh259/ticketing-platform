# Work packages — Migration Keycloak sang ASP.NET Identity + OpenIddict

> Trạng thái: **PLANNED**. Đây là backlog thực thi của [kiến trúc migration](04-migrate-keycloak-to-aspnet-identity-openiddict.md), không phải bằng chứng tính năng đã triển khai. Mỗi task phải được làm trên branch/worktree riêng từ `develop` mới nhất và chỉ task có dependency đã merge mới được bắt đầu. Contract authentication đích đã chốt tại [ADR-011](../adr/011-aspnet-identity-openiddict-auth-contract.md).

## 1. Outcome

Thay Keycloak bằng authorization server .NET có UI đăng ký/đăng nhập/MFA riêng, giữ nguyên business user ID, session BFF, RBAC, permission, audit và khả năng nhận bearer JWT.

## 2. Quy tắc giao task cho agent

- Một agent nhận đúng một task ID trong tài liệu này.
- Agent phải đọc `docs/README.md`, tài liệu `04`, task card tương ứng, source được dẫn và caller/callee trước khi sửa.
- Không giao song song hai task có cùng file ownership, trừ khi làm trên worktree riêng và task sau chỉ bắt đầu sau khi task trước merge.
- Mỗi task phải để lại test chạy được; task security cần negative test.
- Migration phải sinh/review SQL, chạy được trên empty DB và upgrade DB hiện có.
- Không sửa `production/backend/Program.cs` legacy; entry point production là `production/backend/src/Ticketing.Api/Program.cs`.
- Không xóa Keycloak, realm export hoặc mapper trước `IDENTITY-MIG-016`.
- Không ghi token, password, OTP, recovery code, signing key hoặc PII nhạy cảm vào log/báo cáo.
- Báo cáo task đặt tại `docs/reports/YYYY-MM-DD-identity-mig-NNN-<slug>.md` theo mẫu trong [07-migration-agent-prompts-and-handoff.md](07-migration-agent-prompts-and-handoff.md).

## 3. Dependency và thứ tự merge

| Wave | Task có thể thực hiện | Gate để sang wave tiếp theo |
|---:|---|---|
| 0 | `IDENTITY-MIG-001` | ADR và contract được chốt |
| 1 | `IDENTITY-MIG-002` | Auth schema + migration pass |
| 2 | `IDENTITY-MIG-003`, sau đó `004`; `005` có thể bắt đầu sau `002` | OIDC foundation và account transaction pass |
| 3 | `006`, `007`, `013` | Account lifecycle, authorize/login và key runtime pass |
| 4 | `008`, `009`, `010`, `011` theo dependency từng card | BFF, MFA, CSRF và frontend integrated |
| 5 | `012`, `014` | Import/reconciliation và dual-provider tests pass |
| 6 | `015` | Staging canary + rollback drill pass |
| 7 | `016` | Grace window hết, production evidence đầy đủ |

Không merge `IDENTITY-MIG-005` và `007` đồng thời nếu cả hai cùng sửa account controller/DI. Không merge `003`, `004`, `008` đồng thời nếu chưa rebase vì đều chạm authentication registration.

## 4. Definition of Ready chung

- Dependency của task đã merge vào `develop`.
- Working tree sạch, commit base được ghi lại.
- Contract/error code/schema liên quan không còn quyết định mở làm thay đổi kiến trúc.
- Secret/certificate/email sandbox cần cho task đã có owner hoặc task có fake rõ ràng.
- Agent biết chính xác project test cần chạy và file được phép sửa.

## 5. Task cards

<a id="identity-mig-001"></a>
### IDENTITY-MIG-001 — Chốt ADR và contract authentication đích

- **Ưu tiên / độ phức tạp:** P0 / S.
- **Phụ thuộc:** Không.
- **File ownership:** `docs/adr/`, tài liệu `04`–`07`; không sửa production.
- **Kết quả:** ADR quyết định issuer URL, hai cookie, grant types, token format, canonical user ID, forced reset, TOTP MVP, TTL và rollback window.
- **Công việc:**
  1. Đối chiếu ADR-001/002, source auth/session/CSRF và tài liệu migration.
  2. Chốt endpoint URI: `/connect/authorize`, `/connect/token`, `/connect/revocation`, `/connect/logout` và discovery.
  3. Chốt client `ticketing-bff` confidential + PKCE và policy machine clients.
  4. Chốt error codes account/MFA, cookie names/options và lifetime cụ thể theo môi trường.
  5. Ghi rõ phần nào thay thế ADR-002 và điều kiện quay lại Keycloak.
- **Acceptance:** ADR không còn lựa chọn A/B chưa quyết định; mọi task sau liên kết tới cùng contract [ADR-011](../adr/011-aspnet-identity-openiddict-auth-contract.md).
- **Ngoài phạm vi:** NuGet, schema, endpoint code.

<a id="identity-mig-002"></a>
### IDENTITY-MIG-002 — AuthDbContext và schema ASP.NET Identity/OpenIddict

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `001`.
- **File ownership:** `Ticketing.Identity.csproj`, `Infrastructure/Persistence/Auth*`, migration AuthDbContext, DI tối thiểu trong `IdentityModuleExtensions.cs`.
- **Kết quả:** Có `AuthDbContext` schema `auth`, `ApplicationUser<Guid>`, OpenIddict EF stores và mapping UUID 1:1 với `public.users`.
- **Công việc:**
  1. Thêm package tương thích runtime hiện hành và pin version trong project.
  2. Tạo entities/context/factory; không đổi tên context nghiệp vụ hiện tại.
  3. Đổi `Ticketing.Identity.IdentityOptions` thành `TicketingIdentityOptions` để tránh xung đột framework.
  4. Sinh migration forward; review index unique normalized email, legacy subject và FK/mapping user.
  5. Đăng ký context nhưng chưa bật issuer mới.
- **Acceptance:** build 0 lỗi; migration chạy empty DB và upgrade DB fixture; rollback SQL không xóa bảng nghiệp vụ; test mapping cùng UUID và duplicate normalized email.
- **Ngoài phạm vi:** Register/login UI, import user thật.

<a id="identity-mig-003"></a>
### IDENTITY-MIG-003 — OpenIddict server foundation

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `002`.
- **File ownership:** auth-server options/extensions, OpenIddict seed, `Ticketing.Api/Program.cs`, `Ticketing.Api/appsettings*.json`, tests discovery/JWKS.
- **Kết quả:** Server phát discovery metadata/JWKS, authorization code + refresh token + client credentials; PKCE bắt buộc.
- **Công việc:**
  1. Cấu hình endpoint/grant/flow đã chốt ở ADR; không bật implicit/password grant.
  2. Seed idempotent `ticketing-bff` và machine test client với permission nhỏ nhất.
  3. Khai báo claim destinations; không phát PII/permission ngoài contract.
  4. Dùng development certificates chỉ ở Development; production thiếu key phải fail startup.
  5. Thêm health/readiness kiểm tra issuer/config, không in secret.
- **Acceptance:** discovery và JWKS đúng issuer; PKCE thiếu/sai bị từ chối; client/grant/scope không được phép bị từ chối; seed chạy lặp không duplicate.
- **Ngoài phạm vi:** Custom login screen, production key provisioning.

<a id="identity-mig-004"></a>
### IDENTITY-MIG-004 — Bearer validation và dual issuer

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `003`.
- **File ownership:** `IdentityModuleExtensions.cs`, JWT/auth options, claim transformation/normalization, bearer integration tests.
- **Kết quả:** API chấp nhận issuer được bật bằng config; dual-provider phase không trộn claims; local OpenIddict validation hoạt động.
- **Công việc:**
  1. Đặt scheme riêng `KeycloakBearer` và `OpenIddictBearer` trong migration window.
  2. Chọn scheme theo issuer/token handler có kiểm soát; unknown issuer luôn `401`.
  3. Chuẩn hóa `sub`, name, roles, client credential identity và auth strength.
  4. Chứng minh self-signed, wrong audience, expired, wrong issuer bị từ chối.
  5. Giữ policy/RBAC hiện tại không đổi hành vi.
- **Acceptance:** positive/negative bearer matrix pass; không principal nào chứa union claim từ hai token/scheme; config single issuer sau cutover có test.
- **Ngoài phạm vi:** Browser session callback.

<a id="identity-mig-005"></a>
### IDENTITY-MIG-005 — Đăng ký và xác minh email

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `002` và contract `001`.
- **File ownership:** account DTO/controller/service, AuthDbContext transaction helper, Notification integration/outbox, account tests.
- **Kết quả:** Custom API register/confirm/resend tạo `auth.users` và `public.users` cùng UUID, không cấp quyền đặc quyền.
- **Công việc:**
  1. Implement register với normalized unique email, password policy và terms version.
  2. Tạo hai user row atomically; mặc định `pending`, role tối đa `customer` theo ADR.
  3. Phát email confirmation token qua Notification/outbox idempotent.
  4. Confirm một lần; resend response trung tính, rate limit và anti-enumeration.
  5. Audit lifecycle không ghi token/password.
- **Acceptance:** register happy path; duplicate/case variant/concurrent register chỉ có một account; partial failure rollback; token hết hạn/replay bị từ chối; không dò được email tồn tại.
- **Ngoài phạm vi:** Login, reset password, frontend.

<a id="identity-mig-006"></a>
### IDENTITY-MIG-006 — Forgot/reset/change password và lockout

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `005`.
- **File ownership:** password account endpoints/service, rate-limit options/middleware, email template/outbox, password tests.
- **Kết quả:** Password lifecycle hoàn chỉnh bằng ASP.NET Identity token providers, không tự hash/token hóa.
- **Công việc:**
  1. Implement forgot/reset/change password theo contract trung tính.
  2. Cấu hình password policy, confirmed email, lockout threshold/window.
  3. Khi reset/change: cập nhật security stamp, revoke session liên quan và audit.
  4. Rate limit theo IP + account hash; không log email thô nếu không cần.
- **Acceptance:** token hợp lệ/hết hạn/replay, password yếu, account lạ, lockout và session revoke pass; response không cho enumeration.
- **Ngoài phạm vi:** Import Keycloak users.

<a id="identity-mig-007"></a>
### IDENTITY-MIG-007 — Account login cookie và OpenIddict authorize flow

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** `003`, `005`, `006`.
- **File ownership:** account login endpoints, authorize/logout controller, auth-server cookie config, OpenIddict handlers, flow tests.
- **Kết quả:** Custom credential login tạo auth-server cookie; `/connect/authorize` phát code cho `ticketing-bff`; logout xóa đúng cookie.
- **Công việc:**
  1. Validate password bằng SignInManager/UserManager và status local; email chưa confirm/banned/disabled không login.
  2. Bảo vệ `continueUrl`; không open redirect.
  3. Implement authorize consent first-party không hiển thị consent thừa.
  4. Phát code one-time, TTL ngắn, PKCE; callback URI exact match.
  5. Cookie HttpOnly/Secure/Path/SameSite/lifetime theo ADR.
- **Acceptance:** login→authorize→code pass; wrong credentials/lockout/open redirect/code replay/PKCE mismatch fail đúng contract; logout idempotent.
- **Ngoài phạm vi:** `ticketing_session` callback, MFA.

<a id="identity-mig-008"></a>
### IDENTITY-MIG-008 — Chuyển BFF session từ Keycloak sang OpenIddict

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** `004`, `007`.
- **File ownership:** `AuthController.cs`, `SessionService.cs`, `JwtOptions.cs` hoặc replacement, session tests, API appsettings.
- **Kết quả:** Browser flow dùng local issuer nhưng contract `ticketing_session`, `/api/v1/session`, refresh và logout vẫn tương thích.
- **Công việc:**
  1. Bỏ hard-code `/protocol/openid-connect/*`; dùng discovery metadata/typed client.
  2. Đổi code bằng confidential `ticketing-bff` + PKCE; token không về frontend.
  3. Làm provider-neutral `AuthStrength`; giữ guest session.
  4. Refresh/revoke local token và rotate session theo contract đã chốt.
  5. Logout xóa `ticketing_session`, auth-server cookie, login state, CSRF token và revoke authorization/token.
- **Acceptance:** browser E2E login/session/refresh/logout pass; token không xuất hiện trong response/Web Storage/log; guest→user không mất contract cần giữ.
- **Ngoài phạm vi:** Xóa Keycloak adapter.

<a id="identity-mig-009"></a>
### IDENTITY-MIG-009 — TOTP, recovery code và step-up MFA

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** `007`; integration với `008` trước merge cuối.
- **File ownership:** MFA account endpoints/service/DTO, `AuthenticationStrengthEvaluator`, privileged policy, MFA tests.
- **Kết quả:** Setup/confirm/verify/disable/regenerate TOTP hoạt động; token/session có evidence server-owned; privileged endpoint fail-closed.
- **Công việc:**
  1. Implement setup + QR URI, confirm TOTP rồi mới enable, recovery codes chỉ trả một lần.
  2. Pending MFA challenge opaque, single-use, TTL ngắn và rate limit.
  3. Chuẩn hóa `amr=pwd,otp`/`acr`; không nhận claims từ client.
  4. Disable/reset/regenerate yêu cầu recent strong auth và audit.
  5. Không triển khai WebAuthn trong task này.
- **Acceptance:** OTP sai/hết window/replay và recovery reuse fail; admin không MFA `403`, có MFA pass; secret/recovery không vào log.
- **Ngoài phạm vi:** Passkey/WebAuthn, SMS OTP.

<a id="identity-mig-010"></a>
### IDENTITY-MIG-010 — CSRF, CORS và abuse hardening cho account flow

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `005`–`009` đã có endpoint contract.
- **File ownership:** `CsrfMiddleware.cs`, `IdentityRateLimitMiddleware.cs`, cookie helpers/options, security tests.
- **Kết quả:** Không còn exemption rộng `/auth*`; mọi account mutation được bảo vệ nhất quán.
- **Công việc:**
  1. Chỉ exempt protocol callback/backchannel endpoint thật sự cần; account login/register/logout/reset/MFA mutation kiểm Origin/Referer + double-submit.
  2. Đặt `XSRF-TOKEN` `Path=/`; kiểm tra cross-origin frontend contract.
  3. Rate limit riêng register/login/forgot/reset/MFA theo IP và actor/account hash.
  4. Chuẩn hóa response 400/401/403/429 không lộ account/policy detail.
- **Acceptance:** test missing/mismatch token, evil origin, CORS preflight, form POST, exempt callback và rate limit; frontend hợp lệ vẫn hoạt động.
- **Ngoài phạm vi:** Thay toàn bộ CSRF sang framework antiforgery nếu không cần.

<a id="identity-mig-011"></a>
### IDENTITY-MIG-011 — Frontend custom account UI

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** Contract `005`–`010`; có thể dùng mock trước khi backend merge, nhưng E2E chỉ sau merge.
- **File ownership:** `production/frontend/src/auth/`, routes, shared auth/API client, auth styles/tests.
- **Kết quả:** UI login/register/confirm/resend/forgot/reset/MFA/recovery/step-up hoàn chỉnh, không hiển thị Keycloak.
- **Công việc:**
  1. Tách form/state/error theo account contract; giữ return URL an toàn.
  2. Gửi cookie + CSRF; không lưu access/refresh token.
  3. Loading/disabled/error/success và resend cooldown rõ ràng.
  4. Accessibility: label, focus error, keyboard, autocomplete phù hợp; không đưa secret vào telemetry.
  5. Khi API đặc quyền báo MFA required, đưa user vào step-up rồi quay lại thao tác.
- **Acceptance:** component/integration tests các state; E2E register→confirm→login và login→MFA→admin; kiểm tra Web Storage không có token.
- **Ngoài phạm vi:** WebAuthn/passkey, social login.

<a id="identity-mig-012"></a>
### IDENTITY-MIG-012 — Import user Keycloak và forced-reset campaign

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** `002`, `005`, `006`.
- **File ownership:** migration/import command trong Identity module, reconciliation queries/tests, runbook/report; không sửa Keycloak source.
- **Kết quả:** Import idempotent giữ UUID/role/membership/audit, phát forced-reset có kiểm soát và tạo báo cáo reconcile.
- **Công việc:**
  1. Định nghĩa input versioned, dry-run mặc định, checksum và reject file chứa field ngoài allowlist.
  2. Detect duplicate/invalid email/subject/missing business user trước write.
  3. Upsert `auth.users` cùng UUID; không tạo password giả có thể đăng nhập.
  4. Queue email reset qua outbox theo batch/rate; rerun không gửi trùng ngoài policy.
  5. Xuất count/hash reconciliation, không xuất credential/PII thừa.
- **Acceptance:** dry-run/write/rerun/partial failure test; mismatch dừng trước write; DB hiện tại không mất assignment/session/audit.
- **Ngoài phạm vi:** Import password hash trực tiếp.

<a id="identity-mig-013"></a>
### IDENTITY-MIG-013 — Production keys, cleanup và observability

- **Ưu tiên / độ phức tạp:** P0 / M.
- **Phụ thuộc:** `003`.
- **File ownership:** auth-server key loader/options/health, deployment config, cleanup worker, telemetry/tests.
- **Kết quả:** Hai replica dùng chung signing/encryption/Data Protection keys; rotation overlap và token cleanup có bằng chứng.
- **Công việc:**
  1. Load certificate/key từ secret store/mount; production thiếu key fail startup.
  2. Đăng ký old+new signing key trong rotation window, token mới dùng `kid` mới.
  3. Persist/share Data Protection key ring ngoài container.
  4. Cleanup token/authorization hết hạn theo batch; metric success/failure/backlog.
  5. Dashboard/alerts login failure, token error, JWKS/key age và cleanup backlog.
- **Acceptance:** restart/two-replica/rotation test; token cũ valid đến TTL, token mới dùng key mới; không có key/secret trong logs/image.
- **Ngoài phạm vi:** Mua hoặc chọn vendor secret manager.

<a id="identity-mig-014"></a>
### IDENTITY-MIG-014 — Dual-provider integration và regression gate

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** `004`–`013` trừ frontend có thể chạy riêng; cần tất cả trước khi đóng.
- **File ownership:** test projects/harness, test-only fixtures, report evidence; production chỉ sửa khi test tìm ra lỗi thuộc migration.
- **Kết quả:** Một gate tái lập được cho Keycloak legacy + OpenIddict mới, PostgreSQL thật và hai replica.
- **Công việc:**
  1. Chạy test matrix ở tài liệu `04` với positive/negative cases.
  2. Characterization toàn bộ 401/403/session/RBAC/org/MFA/CSRF hiện tại.
  3. Test authorization code/refresh replay, revoke, issuer mix-up và key rotation.
  4. Test import/reconciliation trên snapshot đã che PII.
  5. Lưu command, commit, image digest và kết quả.
- **Acceptance:** build/test sạch; không còn failure chưa phân loại; mọi Sev0/1 đóng; report liên kết evidence.
- **Ngoài phạm vi:** Production traffic.

<a id="identity-mig-015"></a>
### IDENTITY-MIG-015 — Staging canary, cutover và rollback drill

- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phụ thuộc:** `014`.
- **File ownership:** deployment config/scripts được repo quản lý, [06-migration-deployment-runbook.md](06-migration-deployment-runbook.md), evidence report.
- **Kết quả:** Canary staging dùng OpenIddict, forced reset/MFA/session/JWT hoạt động; rollback về Keycloak được diễn tập.
- **Công việc:**
  1. Backup + restore-check; deploy schema/key/config bằng image digest.
  2. Import dry-run/reconcile rồi import nhóm canary.
  3. Route nhóm canary tới provider mới; theo dõi threshold đã chốt.
  4. Rotate signing key và restart/two-replica smoke.
  5. Thực hiện rollback thật trên staging, xác nhận không duplicate/mất user.
- **Acceptance:** checklist runbook ký đầy đủ; bằng chứng request/status/metrics/reconcile; rollback time trong budget.
- **Ngoài phạm vi:** Xóa Keycloak.

<a id="identity-mig-016"></a>
### IDENTITY-MIG-016 — Production cutover và decommission Keycloak

- **Ưu tiên / độ phức tạp:** P0 / L, cần approval vận hành.
- **Phụ thuộc:** `015`, staging observation window pass.
- **File ownership:** production config/deployment, xóa Keycloak adapter sau grace window, docs/ADR/runbook/report.
- **Kết quả:** Production issuer chuyển sang OpenIddict; sau grace window không còn runtime dependency Keycloak.
- **Công việc:**
  1. Canary production, reconcile và forced-reset campaign theo batch.
  2. Chuyển single issuer; ngừng phát Keycloak token nhưng giữ rollback window.
  3. Sau khi token/session legacy hết hạn, thu hồi secret/client và xóa adapter/config/realm runtime.
  4. Không xóa legacy subject/audit trước retention policy.
  5. Cập nhật SSOT và dependency inventory.
- **Acceptance:** SLO/error/security gate pass; không request production nào gọi Keycloak; dependency/container/secret đã thu hồi; final report và incident contacts đầy đủ.
- **Ngoài phạm vi:** Xóa lịch sử migration/audit hoặc dữ liệu cần retention.

## 6. Definition of Done chung

- Acceptance riêng của task pass và có test evidence.
- Build/test project liên quan pass; failure ngoài scope được tái lập trên base và ghi owner.
- Migration/rollback/retry/idempotency được kiểm chứng nếu task ghi dữ liệu.
- Security boundary có negative test; không log secret/PII.
- OpenAPI/config/runbook cập nhật nếu contract thay đổi.
- Báo cáo task ghi branch, commit base/head, file đổi, lệnh test, kết quả, rủi ro còn lại và task kế tiếp.
- Chỉ `IDENTITY-MIG-016` được phép kết luận migration production hoàn tất.
