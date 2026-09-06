# Deployment và release architecture

**Trạng thái:** Draft baseline  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu

- Reproducible, auditable deployment.
- SPA và API có thể release độc lập nhưng tương thích.
- Zero/low downtime cho sales window.
- Rollback/roll-forward rõ ràng và migration an toàn.

## 2. Environments

- `local`: developer-isolated.
- `ci`: ephemeral integration.
- `staging`: production-like, provider sandbox.
- `performance`: isolated load/soak.
- `production`: least privilege, change controls.

Config khác nhau qua environment injection/secret manager; không branch code theo environment tùy tiện.

## 3. Artifacts

- SPA immutable hashed assets + manifest/release ID.
- API/container immutable digest.
- Database migration bundle/version.
- SBOM, provenance và scan results.
- OpenAPI/event schemas versioned cùng release.

Build một lần, promote cùng artifact; không rebuild khác nhau cho staging/production.

## 4. CI pipeline

1. Lint/type/unit/component.
2. Integration/contract/migration tests.
3. Security scans, license/SBOM.
4. Build/sign immutable artifacts.
5. Deploy ephemeral/staging.
6. Critical E2E/smoke.
7. Approval theo risk.
8. Canary production.
9. Automated verification và progressive rollout.

## 5. SPA deployment

- CDN phục vụ hashed assets với cache immutable dài.
- HTML/bootstrap/config cache ngắn hoặc no-cache để trỏ manifest mới.
- Giữ assets của ít nhất vài release để tab cũ không lỗi chunk.
- Route fallback về SPA entry, trừ `/api`, `/auth`, `/webhooks`, assets.
- Runtime config chỉ chứa public values; không có secret.
- Rollback đổi manifest/HTML về release trước.

## 6. API deployment

- Rolling/canary với readiness/liveness/startup probes khác nhau.
- Readiness chỉ true khi node có thể phục vụ an toàn; không phụ thuộc optional analytics.
- Graceful shutdown: ngừng nhận request, drain in-flight, consumer checkpoint.
- Backward-compatible ít nhất N-1 SPA/API trong rollout và tab cũ.
- Rate/connection/timeout budgets cấu hình theo dependency.

## 7. Database migrations

Áp dụng expand-contract:

1. Thêm schema backward-compatible.
2. Deploy code đọc/ghi tương thích cũ+mới.
3. Backfill resumable, throttled, observable.
4. Chuyển read/write path bằng flag/version.
5. Xác minh.
6. Drop/contract ở release sau.

Không chạy migration lock bảng dài trong hot sales window. Migration có dry-run/estimated lock/time và backup/roll-forward plan.

## 8. Progressive delivery

- Internal → 1–5% → 25% → 100% theo health window.
- Canary metrics: technical SLO + booking/payment business metrics.
- Feature flags cho capability rủi ro, không che migration incompatibility.
- Hot event có release freeze trước/đang mở bán trừ incident fix.

## 9. Rollback và roll-forward

Rollback phù hợp khi code/config lỗi và schema backward-compatible. Roll-forward phù hợp khi:

- Data migration đã ghi format mới.
- External side effect đã xảy ra.
- Rollback tạo incompatibility với event/message.

Không tự động rollback chỉ vì payment conversion thay đổi nếu chưa loại trừ business/traffic effect; cần guardrail và human review.

## 10. Secrets và access

- Secret manager, workload identity, short-lived CI credentials.
- Không secret trong repo, image, SPA bundle hoặc log.
- Production deploy permission tách khỏi code merge khi cần.
- Break-glass access time-bound/audited.
- Rotation provider/DB/signing keys có runbook và dual-key window.

## 11. Infrastructure as code

- Network, compute, DB, CDN, queues, IAM, alerts được version-control.
- Plan/review trước apply; drift detection.
- Environment modules tái sử dụng nhưng production parameters/approval riêng.
- Destructive change có explicit approval và backup verification.

## 12. Release checklist

- Scope/changelog/risk/owner.
- Tests, security scan, API compatibility.
- Migration/backfill plan.
- Dashboards/alerts/runbook.
- Provider/dependency quota.
- Canary/rollback criteria.
- Customer/organizer communication nếu downtime/behavior change.
- Post-release reconciliation.

## 13. Disaster recovery

- Document primary region/failure boundary.
- DB PITR/replica/object backup và restore automation.
- DNS/CDN/origin failover có TTL/quyền rõ.
- Không tuyên bố multi-region active-active trước khi booking consistency được thiết kế/test cho nó.
- DR drill gồm payment webhook routing, secrets, queues và reconciliation, không chỉ DB restore.

## 14. Initial deployment recommendation

MVP ưu tiên đơn giản:

- SPA trên CDN/static hosting.
- Modular monolith API/BFF scale horizontal.
- Managed PostgreSQL với PITR.
- Managed object storage.
- Redis/broker chỉ thêm theo ADR và nhu cầu đo được.

Giữ ranh giới module/outbox để tách service sau này, nhưng không trả operational cost microservices trước khi cần.
## 15. Integrated environment

Ephemeral CI environment dùng Docker Compose:

```powershell
docker compose -f infra/docker/docker-compose.integration.yml up --build -d
node scripts/smoke.mjs
docker compose -f infra/docker/docker-compose.integration.yml down -v
```

Compose khởi động PostgreSQL, backend (tự migrate khi `Migrations__ApplyOnStartup=true`) và frontend nginx proxy tới backend. Smoke kiểm tra SPA load, health, guest session, CSRF write, protected API và logout.

## 16. Rollback/roll-forward rehearsal

Local rehearsal dùng `scripts/rehearse-rollback.ps1`:

```powershell
.\scripts\rehearse-rollback.ps1
```

Script xây image baseline từ `HEAD~1`, candidate từ working tree, rồi chạy cùng một PostgreSQL volume qua 4 pha:

1. Baseline deploy + smoke.
2. Candidate deploy + smoke + xác minh migration backward-compatible.
3. Rollback về baseline + smoke.
4. Roll-forward về candidate + smoke.

Nguyên tắc:

- Migration candidate phải dạng expand/additive; baseline vẫn chạy khi `schema_migrations` đã chứa version mới.
- Rollback chỉ áp dụng cho code/config; không tự động đảo schema đã apply.
- Chọn roll-forward khi data migration đã ghi format mới hoặc có external side effect.
> **Archived 2026-09-06 — superseded.** Runbook cũ đã được thay thế bằng quy trình triển khai và nghiệm thu production theo từng module. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
