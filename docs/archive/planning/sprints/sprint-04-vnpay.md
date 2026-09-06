# Sprint 04 — VNPAY sandbox payment

**Trạng thái:** Forecast — phụ thuộc external onboarding  
**Outcome:** PendingPayment order được thanh toán qua VNPAY sandbox, xử lý IPN idempotent và late success đi vào hàng chờ hoàn.

## Điều kiện đầu vào

- VNPAY sandbox credentials, callback/IPN registration.
- Integration contract/signature fixtures đã review.
- Order expiry và `LateSuccessRefundPending` schema/workflow Ready.
- Secret management và webhook ingress sẵn sàng.

## Phạm vi dự kiến

- Payment attempt và signed payment URL.
- Return route chỉ hiển thị/poll status.
- IPN raw-body signature, dedup, amount/currency/order validation.
- Order Paid transition và outbox `OrderPaid`.
- Duplicate/mismatch/unknown/late-success handling.
- Reconciliation job/report baseline.
- Refund-pending operational queue; chưa nhất thiết tự động refund nếu VNPAY capability chưa chốt.

## Ngoài phạm vi

- Provider thứ hai.
- Partial refund/settlement hoàn chỉnh.
- Ticket issuance UI.

## Demo

Sandbox success → Paid một lần; duplicate IPN no-op; expired-order success → `LateSuccessRefundPending`, không phát vé.

## Exit criteria

- Signature/dedup/amount tests pass.
- Browser return không thể tự mark Paid.
- Webhook lag/mismatch/refund-pending có dashboard/alert/runbook.
- Sprint 05 `OrderPaid`/ticket contract Ready.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
