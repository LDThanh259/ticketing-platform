# PAYMENT-001..005 — đóng tạm Phase 8

Ngày evidence: 2026-09-16
Branch: `payment-001-005-phase-8`
HEAD: `219a691 chore: document vnpay environment settings`
Working tree: có thay đổi chưa commit của task/user; report này không commit hoặc reset chúng.

## Kết luận

Phase 8 đã được xác nhận ở mức **PayPal sandbox end-to-end trên Docker local**. Luồng checkout → buyer approval → capture → verified webhook → cập nhật Order/PaymentAttempt thành `Paid` đã chạy thành công. Phase vẫn **chưa production-ready** do reconciliation chưa hoàn chỉnh, behavior test còn thiếu và chưa có staging/rollback evidence.

## Evidence

- Payment endpoints hiện có create attempt, VNPAY IPN, late-success exception, admin exception query và refund request.
- Schema có `payment_attempts`, `payment_provider_events`, `payment_exceptions`; partial unique index bảo đảm một Pending attempt/order.
- Worker hiện chỉ expire Pending attempt quá hạn.
- PayPal sandbox credentials được nạp qua `production/.env` (không tracked); webhook dùng ngrok public URL.

| Lệnh | Kết quả |
|---|---|
| `git status --short --branch` | PASS — branch `payment-001-005-phase-8`, working tree có thay đổi sẵn |
| `git log --oneline --decorate -10` | PASS — HEAD `219a691` |
| `git diff --check` | PASS — chỉ cảnh báo line-ending |
| `dotnet ef migrations list ... --context PaymentDbContext --no-build` | PASS — 3 migrations |
| `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q -m:1 -nodeReuse:false` | PASS — 0 warning, 0 error |
| `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q -m:1 -nodeReuse:false` | PASS — 280 passed, 0 failed, 0 skipped; 1 analyzer warning |

Lần test chạy song song đầu tiên gặp khóa DLL do build/test đồng thời; đã chạy lại tuần tự. Migration đã được apply trong Docker local và API healthy.

## Phase 8B PayPal — implementation hiện tại

- Đã thêm `IPaymentProvider` và `PayPalAdapter`.
- Đã thêm `POST /api/payments/paypal/attempts` dùng Orders API `CAPTURE`; amount đọc từ order server-side.
- Đã thêm capture sau browser return qua `POST /api/payments/paypal/capture`; request dùng PayPal order token và idempotent `PayPal-Request-Id`.
- Đã thêm webhook verification bằng PayPal transmission headers + webhook ID; verified capture completed đi qua transaction/UoW, duplicate event không xử lý lại.
- Đã lưu PayPal capture reference riêng để refund bằng Captures Refund API và `PayPal-Request-Id`.
- Đã thêm migration `AddPayPalProviderReferences` cho provider/capture reference.
- Đã miễn CSRF cho webhook PayPal/VNPAY; webhook vẫn bắt buộc PayPal signature verification.
- Đã build/recreate Docker backend và frontend; ngrok webhook nhận request.

### Sandbox evidence

- PayPal webhook URL: `https://9fc2-123-24-1-208.ngrok-free.app/api/payments/webhooks/paypal`.
- Order `d547a8e4-678b-4a30-8dfc-8ddc2f23bcfa` → `Paid`, capture `15L38796HW751884U`.
- Order `338b91bb-48fe-4e77-bea2-e670c0e1fc43` → `Paid`, capture `70110093PX2781259`.
- Verified webhook responses: HTTP `200 OK`.
- Browser return chỉ khởi động capture; trạng thái cuối lấy từ verified webhook.

## Gap và Phase 8B PayPal còn lại

- Reconciliation worker chưa gọi `QueryPaymentAsync`/`QueryRefundAsync`; cần hoàn thiện trước staging.
- DI hiện đăng ký PayPal provider cho route PayPal riêng; bước tiếp theo là chọn provider bằng `Payment__Provider` cho flow chung.
- Thêm behavior tests cho server-owned amount, invalid/duplicate webhook, atomic Paid/Sold/outbox, late success, refund idempotency và provider timeout.
- Chưa có behavior tests đầy đủ cho invalid signature, amount mismatch, duplicate webhook, late success, refund idempotency/race và provider timeout.
- Chưa có sandbox refund E2E evidence cho phiên chạy này.
- Chạy tiếp staging runbook và rollback drill trước khi mở production.

Đến khi các gate này pass, trạng thái vẫn **không production-ready**.
