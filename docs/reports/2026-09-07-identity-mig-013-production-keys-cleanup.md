# Bàn giao IDENTITY-MIG-013 — Production keys, cleanup và observability

- Ngày: 2026-09-07
- Branch: `identity-mig-013-production-keys-rotation`
- Commit base/head: `514ca21` (develop) → commit `feat(identity): add key rotation token cleanup observability` trên branch này
- Trạng thái: DONE

## Contract và quyết định

- Trước: 1 PFX dùng chung cho signing+encryption (`IdentityModuleExtensions`), chưa có rotation old+new; Data Protection persist file khi !Development nhưng **không `SetApplicationName`** (app name mặc định = content root → khác nhau giữa replica); chưa có cleanup token hết hạn; chưa có metric.
- Sau:
  - **Rotation overlap**: cấu hình `AuthServer:PreviousSigningCertificatePath` (+password). Ngoài Development: nếu có cert cũ → `AddEncryptionCertificate` + `AddSigningCertificate` cho cả old và new. OpenIddict ký token mới bằng signing credential có `NotAfter` xa nhất, JWKS expose cả hai key → token cũ hợp lệ tới hết TTL; kid = thumbprint cert (không cần plumbing). Cert mới phải có `NotAfter` xa hơn cert cũ (ghi chú trong code + runbook).
  - **Data Protection**: thêm `SetApplicationName("ticketing-platform")` để mọi replica dùng chung key ring (không phụ thuộc content root); vẫn `PersistKeysToFileSystem(AuthServer:DataProtectionKeyPath)` ngoài Development.
  - **Cleanup worker**: `OpenIddictTokenCleanupWorker` (nhánh Postgres): xoá token OpenIddict hết hạn theo batch EF (`ExpirationDate < now`, BatchSize mặc định 500, Interval 60 phút, chạy ngay khi start) + xoá authorization orphan (không còn token tham chiếu, `CreationDate` > 7 ngày) bằng SQL raw (model EF authorization không có `ExpirationDate` — xác minh từ migration `InitialAuthSchema`). Báo cáo PrunedTokens/PrunedAuthorizations/Backlog.
  - **Observability**: `IdentityMetrics` (System.Diagnostics.Metrics): `identity.login.failures` (đếm khi login/login-mfa thất bại 401/LoginFailed), `identity.token_cleanup.pruned|errors`, `identity.token_cleanup.backlog` (observable gauge). Repo chưa có Prometheus/OTel exporter — counters sẵn sàng cho exporter; ngoài ra log có cấu trúc (Serilog) + biến config + hướng dẫn runbook.
  - Readiness (`AuthServerReadinessCheck`) mở rộng: check Data Protection directory tồn tại và file signing certificate tồn tại ngoài Development.
- Quyết định không làm: bắt buộc `EncryptionCertificatePath` riêng (breaking config — hiện fallback dùng chung PFX như trước); dùng `IOpenIddictTokenManager.PruneAsync` (chưa thấy trong surface 5.4.0 dùng được — custom EF/SQL tương đương, có model-test bảo vệ mapping); index riêng trên `ExpirationDate` (cần migration Auth mới — defer khi scale); dashboard Grafana thật (không có hạ tầng metrics trong repo — chỉ counter/log/config sample).

## Dependency đã xác minh

- Task 003 đã merge: `AddOpenIddict().AddServer(...)` + fail-fast production issuer HTTPS / DP path / signing path; Dev dùng development cert.
- OpenIddict 5.4.0: đăng ký nhiều `AddSigningCertificate` hợp lệ; selection theo NotAfter xa nhất (kiểm chứng tài liệu); entity EF token có `ExpirationDate`/`AuthorizationId`, authorization không có `ExpirationDate`.

## File đã đổi

| File | Thay đổi | Lý do |
|---|---|---|
| `AuthServerOptions.cs` | thêm `PreviousSigningCertificatePath/Password` | Rotation config |
| `IdentityModuleExtensions.cs` | đăng ký old+new cert ngoài Development; `SetApplicationName`; register `OpenIddictTokenCleanupWorker` | Rotation + DP + cleanup DI |
| `AuthServerReadinessCheck.cs` | check DP dir + signing file tồn tại | Health cho keys |
| `Api/AccountController.cs` | tăng `identity.login.failures` khi login/login-mfa thất bại | Metrics |
| `Infrastructure/IdentityMetrics.cs` | thêm | Counters/gauge chuẩn .NET |
| `TokenCleanupOptions.cs` | thêm | Config `Identity:TokenCleanup` |
| `Infrastructure/OpenIddictTokenCleanupWorker.cs` | thêm | Cleanup theo batch |
| `Ticketing.Api/appsettings.json` | thêm `Identity:TokenCleanup` | Cấu hình mặc định |
| `docs/.../06-migration-deployment-runbook.md` | thêm biến rotation/cleanup | Config/runbook cập nhật |
| `tests/AuthServerKeyRotationTests.cs` | thêm | Chứng minh 2 signing+encryption credentials (rotation overlap) |
| `tests/AuthDbContextModelTests.cs` | thêm 2 test mapping token/authorization | Bảo vệ cleanup EF |

## Test evidence

```text
dotnet build Ticketing.Identity.csproj --nologo -v q        → 0 warn / 0 err
dotnet test Ticketing.Api.Tests.csproj --nologo -v q        → Passed: 264 / 264
```
Test mới: `AuthServerKeyRotationTests` (đăng ký old+new → 2 signing + 2 encryption credentials với thumbprint khác nhau, không cần DB), `AuthDbContextModelTests` (token có `ExpirationDate`+`AuthorizationId` timestamptz/uuid; authorization chỉ có `CreationDate` — cơ sở cho cleanup SQL).

## Negative evidence

- Startup ngoài Development vẫn fail khi thiếu `AuthServer:SigningCertificatePath` hoặc DP path (giữ từ MIG-003 + check mới của readiness).
- Readiness unhealthy khi DP directory/file signing certificate không tồn tại.
- Cleanup chỉ xoá token/authorization hết hạn/orphan (không đụng token hợp lệ, không đụng account/RBAC).
- Không log/đưa private key hay password vào metric/log; kid/thumbprint/expiry là thông tin public an toàn.

## Observability

- Metric name: `identity.login.failures`, `identity.token_cleanup.pruned`, `identity.token_cleanup.errors`, `identity.token_cleanup.backlog` (meter `ticketing.identity`).
- Log cleanup mỗi vòng: `OpenIddict token cleanup run complete. PrunedTokens=… PrunedAuthorizations=… Backlog=…`.
- Dashboard/alert (gợi ý cho MIG-015 staging, khi có OTel collector): login-failures tăng đột biến theo IP/account (kết hợp rate-limit 429), token_cleanup.errors > 0, backlog > 0 liên tục, JWKS key age theo thumbprint trong log/health.

## Rủi ro còn lại

1. `SetApplicationName("ticketing-platform")` làm DP keys cũ (mặc định theo content root) không dùng được nữa — session/reset token dev cũ bị vô hiệu một lần khi deploy (an toàn, đúng hướng cho shared ring).
2. Rotation chưa chạy thử hai replica staging (cần MIG-015 canary) — unit đã chứng minh 2 credentials đăng ký; JWKS 2-kid và restart/two-replica cần staging evidence (ghi ở 014/015 gate).
3. Encryption vẫn fallback dùng chung PFX với signing khi chưa cấu hình cert encryption riêng — nâng cấp sau nếu ops muốn tách.
4. Không bổ sung index `ExpirationDate` (cần migration Auth mới + run Postgres-gated) — cleanup dùng `OrderBy(Id)` batch; khi bảng lớn cần index.
5. Cleanup ban đầu dùng EF/SQL custom; được chuyển sang `IOpenIddictTokenManager/IOpenIddictAuthorizationManager.PruneAsync` chuẩn OpenIddict 5.4 trong follow-up `fix(identity): use openiddict manager prune` (xử lý đúng token Status=invalid không ExpirationDate + authorization invalid/ad-hoc, batch tối ưu).

## Rollback

1. Rotation: bỏ `AuthServer__PreviousSigningCertificatePath` khỏi config → quay lại 1 cert (JWKS chỉ còn key hiện tại); token cũ vẫn hợp lệ tới TTL nhờ key cũ nằm trong signing credentials tới lúc deploy lại.
2. Cleanup: đặt `Identity:TokenCleanup:Enabled=false` → worker không đăng ký; không xoá gì thêm.
3. Metrics: vô hại, không rollback phức tạp.

## Task kế tiếp

- IDENTITY-MIG-014 — Dual-provider integration & regression gate: dependency 004–013 đã gần đủ (013 vừa merge) — cần build harness matrix + characterization; frontend có thể chạy riêng. Chuẩn bị evidence PostgreSQL thật + hai replica cho 013 tại gate này.
