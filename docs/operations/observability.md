# Observability và vận hành sự cố

**Trạng thái:** Draft baseline  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu

Trả lời nhanh bốn câu hỏi: người dùng có mua được vé không, invariant có bị vi phạm không, dependency nào gây lỗi, và cần hành động gì.

## 2. Telemetry standards

- Structured logs, metrics và distributed traces dùng schema thống nhất.
- Mọi request/event/job có `correlationId`; async có `causationId`/`messageId`.
- Attributes: service, environment, release, region, route template, status/error code, tenant/event/show IDs đã kiểm soát cardinality.
- Không log token, cookie, OTP, secret, QR raw, buyer PII hoặc raw payment payload.
- Client error gắn release/session-anonymous ID và correlation ID; privacy review trước RUM.

## 3. Metrics

### Platform

- Request rate/error/duration theo route/status.
- CPU, memory, GC, thread/event-loop lag.
- DB connections, latency, locks/deadlocks, replication lag.
- Cache hit/error, queue depth/age, outbox oldest age/DLQ.

### Business critical

- Hold attempts/success/conflict/expired/released.
- Active holds và inventory invariant violation count.
- Orders created/paid/expired; checkout conversion.
- Payment webhook received/invalid/duplicate/processing lag/mismatch.
- Ticket issuance lag/failures.
- Check-in accepted/rejected theo reason.
- Auth failures, MFA/step-up failures, authorization denied anomalies.

Metric label không dùng user/order ID có cardinality cao.

## 4. Logs

- INFO cho state transition quan trọng dạng structured event.
- WARN cho retry/degraded/late provider event.
- ERROR cho operation thất bại cần điều tra.
- Không log exception giống nhau ở mọi layer.
- Audit log tách operational log, retention/quyền riêng.
- Sampling chỉ áp dụng verbose logs; không sample audit/payment transition bắt buộc.

## 5. Traces

Trace customer flow qua edge → BFF/API → DB/outbox → consumer/provider adapter. Luôn sample:

- Error/slow requests.
- Payment/refund/ticket issuance.
- Một tỷ lệ booking success đủ phân tích.

Async propagation mang trace context nhưng consumer vẫn validate message độc lập.

## 6. Dashboards

- Executive sales health: funnel, paid, provider status.
- Booking hot path: latency/error/conflict, DB locks, active/expired hold.
- Payment: webhook lag, mismatch, late success, reconciliation.
- Ticket/admission: issuance lag, scanner health, reject reason.
- Platform: service/dependency saturation, deployment markers.
- Security: auth anomaly, rate limits, privileged/audit events.

## 7. SLO và alert

Alert dựa trên user impact/SLO burn, không chỉ CPU:

- Booking availability/error burn rate.
- Hold p95/p99 vượt target liên tục.
- Payment webhook oldest unprocessed > threshold.
- Paid order thiếu ticket > threshold.
- Inventory invariant violation > 0 là page ngay.
- Outbox/DLQ backlog tăng không drain.
- Check-in rejection/error spike tại event live.

Mỗi alert có severity, owner, dashboard, runbook, silence policy và escalation.

## 8. Runbook template

- Symptoms và user impact.
- Immediate safe checks.
- Dashboard/query/log links.
- Mitigation/degradation/feature flag.
- Không được làm gì (ví dụ sửa DB thủ công không audit).
- Escalation contacts/provider.
- Recovery verification và reconciliation.
- Post-incident follow-up.

Runbook tối thiểu: booking latency, DB saturation, payment webhook outage, ticket issuance backlog, realtime outage, scanner outage, bad deployment, suspected breach.

## 9. Incident process

- Incident Commander, Operations, Communications và Subject Matter Expert roles.
- Timeline UTC, decision log và correlation IDs.
- Ưu tiên bảo vệ consistency/financial records; có thể pause sales.
- Customer/organizer communication theo impact và legal policy.
- Blameless postmortem cho Sev 0/1: root/contributing factors, detection gap, action owner/deadline.

## 10. Synthetic checks

- Public event/map fetch.
- Auth/session bootstrap bằng test identity an toàn.
- Test-event hold/create-order sandbox path.
- Payment provider health/signature fixture, không charge thật.
- Scanner validation trên test ticket.

Synthetic inventory tách production inventory thật và auto-clean.

## 11. Retention

- Metrics high-resolution theo capacity/cost.
- Operational logs ngắn hơn audit/financial logs.
- Trace sampling theo risk.
- Audit retention theo legal policy; immutable/tamper-evident khi cần.
- Access telemetry theo least privilege và audit.

## 12. Operational readiness review

Trước launch/hot sale xác nhận:

- Dashboards/alerts/runbooks có owner.
- Capacity/headroom và dependency quotas.
- On-call, provider contacts, escalation.
- Backup/restore/reconciliation.
- Feature flags: pause sales, disable provider, degrade realtime.
- Deployment freeze window và rollback artifact.

