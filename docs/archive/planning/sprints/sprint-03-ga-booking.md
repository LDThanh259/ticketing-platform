# Sprint 03 — GA booking

**Trạng thái:** Forecast — phải refinement sau Sprint 02  
**Outcome:** Customer hoặc guest hợp lệ có thể giữ GA inventory 15 phút và tạo một order PendingPayment với giá server-side.

## Điều kiện đầu vào

- Published show/GA offering.
- GA locking/idempotency ADR và schema accepted.
- Guest/auth policy đủ rõ.
- Hold/order OpenAPI và error codes Ready.

## Phạm vi dự kiến

- Availability snapshot GA.
- Atomic GA hold, TTL 15 phút, release/expiry worker.
- Idempotent create hold/order.
- Server price snapshot VND và terms acceptance.
- Checkout SPA trước payment.
- Realtime/polling invalidation cơ bản.
- Metrics/reconciliation cho holds.

## Ngoài phạm vi

- VNPAY handoff/webhook.
- Reserved seat.
- Discount/promotion.

## Epic-level tasks cần refinement

- [ ] GA inventory/hold/order migrations.
- [ ] Hold/order APIs và idempotency store.
- [ ] Expiry worker + on-access reclaim.
- [ ] Checkout UI/countdown/reload recovery.
- [ ] Guest verification baseline.
- [ ] Concurrency/failure/E2E tests.
- [ ] Hold dashboards/alerts/runbook.

## Demo

Nhiều customer tranh GA capacity; customer thành công có hold 15 phút, tạo đúng một PendingPayment order và reload vẫn khôi phục được.

## Exit criteria

- GA invariant không vi phạm dưới concurrency test.
- Hold expiry/retry/idempotency pass.
- Price lấy từ server và snapshot đúng.
- Sprint 04 VNPAY sandbox/contract đạt Ready.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
