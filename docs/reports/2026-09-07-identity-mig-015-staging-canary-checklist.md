# Bàn giao IDENTITY-MIG-015 — Staging canary, cutover và rollback drill

- Ngày: 2026-09-07
- Branch: `identity-mig-015-staging-canary-checklist` (nhánh repo-managed)
- Commit base/head: `40dcb24` (develop) → commit `docs(identity): add mig-015 canary cutover checklist` trên branch này
- Trạng thái: **PARTIAL** — hoàn thành phần repo-managed (runbook checklist + hiệu chỉnh config knob); MỌI bước execution cần staging/production + approval vận hành (environment blocker), không tạo evidence giả.

## Contract và quyết định

- Phần repo-managed đã làm (đúng file ownership card: deployment config/scripts + `06` runbook + evidence report):
  1. Runbook `06` §12: checklist canary/cutover/rollback 9 bước kèm evidence placeholder, threshold đo, email-sender gap nhắc rõ.
  2. Sửa `06` §2: knob routing thực tế = `AuthServer:BearerMode` (`SelectBearerScheme`: Keycloak|Dual|OpenIddict); biến cũ `Authentication__Provider` KHÔNG được code bind → gỡ khỏi danh sách khỏi hiểu lầm.
- Chưa làm (cần environment): deploy staging, import write DB thật, forced-reset email campaign, canary login, protocol E2E, two-replica, rollback drill.

## Dependency đã xác minh

- 001–014 đã merge (develop head `40dcb24`): schema/issuer/custom UI/CSRF/MFA/import/keys/cleanup/metrics/gate harness.

## File đã đổi

| File | Thay đổi | Lý do |
|---|---|---|
| `docs/module-identity/06-migration-deployment-runbook.md` | §2 sửa knob `AuthServer:BearerMode`; §12 checklist MIG-015 | Artifact repo-managed của 015 |

## Blockers (environment/ops — không phải code)

1. Không có **staging environment** (host, Postgres thật, issuer HTTPS, secret/cert, Data Protection shared volume) trong session này để chạy checklist.
2. Consumer email cho outbox `identity.email_confirmation_requested` / `password_reset_requested` đã được thêm và đăng ký trong Notification; forced-reset campaign vẫn cần chạy trên staging với email sandbox để chứng minh delivery.
3. **Approval vận hành/owner** cho change window + secret/cert production (ADR/07: chỉ owner cung cấp).
4. Rollback drill & canary yêu cầu Keycloak runtime read-only tại staging + snapshot PII đã che do vận hành cung cấp.

## Test evidence (phần làm được)

```text
Không có thay đổi production code trong 015 → không có test chạy mới.
Regressions local hiện tại: API suite 272/272; staging canary/protocol E2E chưa chạy.
```

## Rủi ro còn lại

- 015 không thể DONE tới khi chạy trên staging thật với checklist §12 điền đủ + evidence §11; phần còn thiếu không phải lỗi code đã biết mà là environment/dependency email.
- 016 (production cutover + decommission) phụ thuộc 015 pass + grace window — CHƯA sẵn sàng, chỉ được kết luận bởi task 016 theo 05 §6.

## PostgreSQL verification — 2026-09-10

- Container `docker-postgres-1` đang chạy và healthcheck báo `healthy`; kết nối TCP `localhost:5432` có phản hồi.
- EF idempotent SQL generation: PASS cho `IdentityDbContext`, `MapDefinitionDbContext` và `CatalogDbContext`.
- Migration apply: PASS sau khi Docker/WSL được khởi động lại. Forward migration đã apply cho `IdentityDbContext`, `MapDefinitionDbContext` và `CatalogDbContext`; lần chạy thứ hai báo database đã up to date.
- Schema verification: PASS. Có `public.map_versions`, `public.shows.MapVersionId`, `IX_map_versions_CatalogVenueId_VersionNumber`, `IX_shows_MapVersionId`; migration history có đủ 13 migration.
- Trước khi hồi phục Docker, lần apply ngày 2026-09-10 từng bị lỗi `42501 ... Read-only file system`; không reset volume, không đổi password và không tạo dữ liệu mới trong quá trình khắc phục.
- Email sandbox support: code đã hỗ trợ cấu hình `Notification:Email:SandboxMode=true`, gửi payload `X-Sib-Sandbox=drop`; local payload regression PASS. Chưa gọi Brevo vì môi trường chưa có API key, nên delivery smoke gate vẫn OPEN.

## Rollback

- Phần repo-managed hiện chỉ là docs — revert nếu cần, không ảnh hưởng runtime.

## Task kế tiếp

- IDENTITY-MIG-016 — Production cutover/decommission: blocked bởi 015 staging pass + approval vận hành (không làm trước).
