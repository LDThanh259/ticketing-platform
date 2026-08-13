# Chiến lược kiểm thử

**Trạng thái:** Draft baseline  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu chất lượng

- Bảo vệ invariant inventory/order/payment/ticket/check-in.
- Phát hiện breaking API/schema trước deploy.
- Chứng minh hệ thống đạt capacity/NFR bằng dữ liệu.
- Cho phép release nhỏ, quan sát được và rollback/roll-forward an toàn.

## 2. Risk-based testing

| Mức | Khu vực | Yêu cầu |
|---|---|---|
| Critical | Hold, payment webhook, ticket issuance, refund, check-in | Unit + DB integration + concurrency + failure injection + E2E |
| High | Auth/tenant isolation, event publish, pricing | Unit + integration + security + E2E |
| Medium | Search, dashboard, exports | Integration + UI/E2E representative |
| Low | Cosmetic/non-critical preferences | Component/visual/manual exploratory khi cần |

Coverage phần trăm chỉ là tín hiệu; branch xử lý invariant/failure bắt buộc có test cụ thể.

## 3. Test layers

### Unit

- State transition và business rule thuần.
- Money/discount/timezone/expiry.
- Permission policy và error mapping.
- Map geometry/schema migration.

Không mock implementation details; dùng deterministic clock/ID provider.

### Component/frontend

- Forms, loading/error states, route guards.
- Seat legend/list alternative, modal focus, keyboard.
- Query cache invalidation và reconnect.
- Visual regression cho design-system components.

### Integration

- API + real database container.
- Transaction, constraints, migrations, outbox/inbox.
- Identity provider/payment provider qua sandbox/faithful stub.
- Object storage/upload scanning behavior.

### Contract

- OpenAPI validation/lint/diff.
- Generated SPA client compile.
- Provider webhook fixtures/signature verification.
- Event schema compatibility cho consumers.

### End-to-end

- Publish event.
- Customer hold → order → payment success → ticket.
- Hold expiry/conflict/price change.
- Refund/revoke.
- Check-in accepted/already-used/wrong-event.
- Tenant isolation và privileged actions.

## 4. Critical concurrency suites

- N clients tranh một seat: đúng một active hold.
- Multi-seat all-or-nothing: không partial hold khi một seat unavailable.
- GA oversubscription: held + sold không vượt capacity.
- Create order retry: một hold/một order.
- Duplicate/reordered payment events: một Paid transition, đúng ticket count.
- Expiry vs payment success đồng thời: kết quả theo policy và có exception khi late.
- Concurrent check-in: một Accepted.
- Map/version concurrent edits: stale `If-Match` bị từ chối.

Các test chạy lặp đủ lớn và kiểm tra DB invariants sau cùng, không chỉ HTTP response.

## 5. Failure injection

Kill/restart tại các điểm:

- Sau DB commit, trước outbox publish.
- Sau broker delivery, trước inbox commit.
- Giữa ticket issuance và email delivery.
- Expiry worker đang xử lý batch.
- Realtime connection mất và reconnect storm.
- Payment provider timeout/duplicate callback.

Kết quả mong đợi: retry/reconciliation phục hồi, không mất acknowledged transaction, không side effect trùng.

## 6. Performance testing

- Microbenchmark map parse/render/hit-test.
- API load theo traffic mix, không chỉ một endpoint.
- Hot-show contention và normal-show distribution.
- Soak 4–8 giờ để phát hiện leak/backlog/connection exhaustion.
- Burst 2x peak trong 5 phút.
- Realtime connection count và reconnect storm.
- Check-in tại mạng latency/loss tương tự venue.

Dataset phải có 1k/10k/50k seats, price tiers và realistic order history. Báo cáo gồm p50/p95/p99, error, saturation, DB locks, queue lag.

## 7. Security testing

- SAST, secret scan, dependency/SBOM và container scan trong CI.
- DAST trên staging.
- Authorization matrix tests, IDOR/tenant crossover.
- CSRF, XSS rich text, upload validation, webhook forgery/replay.
- Rate-limit/bot abuse tests cho hold/login/check-in.
- Pen test trước pilot thanh toán thật và sau thay đổi auth/payment lớn.

## 8. Data/migration testing

- Migration từ production-like snapshot.
- Forward/backward compatibility trong rolling deploy.
- Backfill resumable/idempotent.
- Restore backup rồi chạy integrity/reconciliation.
- Published map/event revision không bị mutation.
- PII masking/retention deletion không phá FK/audit.

## 9. Environments và test data

- Local: containerized dependencies, fake provider.
- CI: isolated DB/schema, deterministic fixtures.
- Staging: production-like topology, provider sandbox, synthetic PII.
- Performance: tách khỏi shared staging để số liệu tin cậy.
- Không sao chép raw production PII vào non-production.

## 10. CI quality gates

Pull request:

- Format/lint/type check.
- Unit/component/integration impacted.
- OpenAPI/event schema compatibility.
- Migration validation.
- Security scans theo policy.
- Bundle budget.

Pre-production:

- Critical E2E.
- Smoke migrations.
- Performance regression threshold.
- Deployment/rollback rehearsal cho change rủi ro.

## 11. Release verification

- Synthetic browse → hold (test inventory) → order sandbox.
- Webhook canary và outbox health.
- Error/latency/DB/queue dashboards so với baseline.
- Business invariant queries.
- Automated rollback trigger chỉ cho lỗi kỹ thuật an toàn; schema/data change ưu tiên roll-forward có kế hoạch.

## 12. Defect policy

- Sev 0: mất tiền, overbooking, data breach, toàn bộ booking down — stop/revert/incident.
- Sev 1: critical flow thất bại diện rộng, không workaround.
- Sev 2: chức năng quan trọng có workaround.
- Sev 3: minor/cosmetic.

Không release với known Sev 0/1. Risk acceptance phải có owner, expiry và mitigation.

## 13. Traceability

Mỗi critical requirement liên kết:

```text
Requirement -> Domain invariant -> API operation -> Test cases -> Metrics/alert -> Runbook
```

## 14. Exit criteria cho pilot

- Critical journeys pass trên supported browsers.
- Concurrency/failure suites không vi phạm invariant.
- Load đạt 1x target + burst 2x.
- Threat model mitigations critical/high hoàn tất.
- Restore drill, payment reconciliation và incident drill thành công.
- On-call dashboard/runbooks và contact provider sẵn sàng.

