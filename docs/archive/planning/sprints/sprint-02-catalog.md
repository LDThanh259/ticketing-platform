# Sprint 02 — Organizer catalog và publish

**Trạng thái:** Forecast — phải refinement sau Sprint 01  
**Outcome:** Organizer có thể tạo event, show và GA ticket offering hợp lệ rồi publish theo review policy.

## Điều kiện đầu vào

- Foundation/session/tenant authorization hoạt động.
- Event/show/ticket-type schema và OpenAPI đạt Ready.
- Asset upload security decision đủ cho banner MVP.
- `EventReviewPolicy` Required/Optional có rules tối thiểu.

## Phạm vi dự kiến

- Event/show draft CRUD với optimistic concurrency.
- GA ticket type: VND price, capacity, sales window, per-order limit.
- Validation timezone/time ordering/capacity/currency.
- Submit-review/auto-publish command và immutable public revision.
- Public event list/detail API và SPA routes cơ bản.
- Audit và telemetry publish.

## Ngoài phạm vi

- Reserved seating/map production.
- Search engine nâng cao.
- Promotion/dynamic pricing.
- Payment/checkout.

## Epic-level tasks cần refinement

- [ ] Physical schema/migrations cho venue/event/show/revision/ticket type.
- [ ] Organizer API + authorization + ETag.
- [ ] Event wizard/form và draft recovery.
- [ ] Publish validation/review policy.
- [ ] Public read model/list/detail.
- [ ] Asset upload allowlist/scan.
- [ ] Integration/E2E/audit/metrics.

## Demo

Organizer tạo event + show + GA 1.000 vé giá VND, publish, customer mở public detail.

## Exit criteria

- Draft không hợp lệ không publish được.
- Published revision immutable và public đọc được.
- Tenant isolation/audit tests pass.
- Sprint 03 hold/order contracts đạt Ready.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
