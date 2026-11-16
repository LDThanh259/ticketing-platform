# Payment

## Chức năng

1. Khởi tạo provider payment attempt và checkout (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:284-533`).
2. Nhận provider webhook và reconcile payment (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:711-810,1047-1092`).
3. Admin xem/đối soát/acknowledge exception (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:81-255`).
4. Refund và báo cáo refund ngày (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:68-78,257-282`).

Payment lưu trạng thái attempt riêng với order. Khách tạo attempt cho order của chính mình; handler kiểm tra order còn payable, số tiền/currency hợp lệ và idempotency trước khi gọi provider. Provider callback hoặc reconcile admin không tự sửa order ở controller: cả thành công, hoàn tiền, thanh toán đến muộn và ngoại lệ đều chuyển qua settlement service để giữ một bộ quy tắc cập nhật nhất quán (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:284-399,711-810,1005-1092`; settlement policy được nêu tại `production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:28-32`).

## Endpoints

`MapPaymentEndpoints` đăng ký các routes; VNPay routes chỉ được map khi `Payment:Vnpay:Enabled=true` (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:40-78`).

| Method / path | Handler; request → response | Access, error and data effect |
|---|---|---|
| POST `/api/payments/attempts` | `CreateAttempt`; JSON `{orderId}` và header `Idempotency-Key`; trả attempt ID cùng URL chuyển người dùng sang checkout provider (nếu provider trả URL) (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:43-46,284-399`; `CreateAttemptRequest` tại `production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:1463`). | Phải đăng nhập và là buyer sở hữu order. 400 thiếu order/key; 404 order không tồn tại/không thuộc actor; 409 order không payable, hold sắp hết hạn, đã có attempt active/unknown, amount không dương hoặc currency không hỗ trợ. INSERT attempt và provider-fee record trước/sau provider setup theo nhánh xử lý. |
| GET `/api/payments/webhooks/vnpay/ipn` | `VnpayIpn`; provider query params → provider ack (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:46`). | Provider signature/IPN validation; idempotent settlement; see handler. |
| POST `/api/payments/webhooks/vnpay/ipn` | `VnpayIpn`; provider JSON/form → provider ack (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:46`). | Same validation/settlement; no buyer auth. |
| POST `/api/payments/paypal/attempts` | `CreatePayPalAttempt`; JSON `{orderId}` + idempotency header → attempt/approval link (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:48,427-533`; `CreateAttemptRequest` at `production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:1463`). | Authenticated buyer; 400 missing order ID/key; 404/409 payable/provider/currency/key conflicts; attempt + fee record, provider checkout call. |
| POST `/api/payments/paypal/capture` | `CapturePayPalPayment`; JSON `{orderToken}` là token checkout trả về từ PayPal; response mô tả kết quả capture và trạng thái settlement (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:49,1005-1045`). | Phải đăng nhập; 400 nếu token rỗng, 404 nếu không tìm thấy attempt liên quan. Gọi PayPal capture rồi chỉ áp dụng payment nếu kết quả provider được xác minh; lỗi mạng/timeout có thể để trạng thái cần reconcile vì không thể biết chắc provider đã capture hay chưa. |
| POST `/api/payments/webhooks/paypal` | `PayPalWebhook`; raw JSON body + PayPal signature headers → status acknowledgement (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:50-52,711-810`). | Rate limited by IP; 413 body >64KB, 400 invalid envelope/signature; verifies provider, persists event key, applies idempotent settlement. |
| GET `/api/admin/payment-exceptions` | `ListExceptions`; query page/pageSize/type/status/requiresManualReview/excludeAcknowledged → paged exception projection (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:53-57,81-140`). | Permission `financial.payments.review.global` + `PrivilegedMfa`; SELECT only. |
| POST `/api/admin/payment-exceptions/{id}/reconcile` | `ReconcileManualReview`; ID exception trên path, không body; trả trạng thái provider vừa truy vấn, kết quả xử lý và phần mô tả (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:58-62,142-216`). | Cần permission review toàn cục và `PrivilegedMfa`; 404 nếu exception vắng; 409 nếu status/type/provider/reference không thể reconcile. Gọi provider để truy vấn giao dịch; kết quả được chuyển tới settlement service để cập nhật payment/order rồi ghi audit. |
| POST `/api/admin/payment-exceptions/{id}/acknowledgement` | `SetManualReviewAcknowledgement`; body `{acknowledged:boolean}`. `true` đánh dấu người xử lý đã xác nhận exception; `false` bỏ xác nhận. Trả trạng thái acknowledgement hiện hành (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:63-67,218-255`). | Cần permission review toàn cục và `PrivilegedMfa`; 404 exception không có, 409 nếu exception không ở trạng thái cho phép. UPDATE người và thời gian acknowledgement, sau đó ghi audit riêng. |
| POST `/api/admin/payments/{id}/refunds` | `Refund`; path payment attempt ID; body gồm mã/lý do refund, `RefundReason`, cờ cho phép override vé đã check-in và `OverrideReason`. Trả kết quả provider/settlement (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:68-72`; DTO record `production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:1465-1466`). | Cần refund permission và `PrivilegedMfa`; lỗi domain nếu payment chưa ở trạng thái hoàn được, amount/status không hợp lệ hoặc idempotency conflict. Provider refund là external call; sau đó settlement cập nhật payment/order và audit. Override checked-in cần lý do theo DTO validation. |
| GET `/api/admin/payments/refunds/daily?date=` | `DailyRefundReport`; UTC date → currency grouped count/gross amounts (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:73-77,257-282`). | Review permission + MFA; read-only; `providerFeesIncluded=false`. |
| POST `/internal/payments/paypal/simulate-webhook` | simulated webhook lambda; `{OrderId,AmountMinor,Currency,TransactionId,Attempt?}` → `{status,outcome,eventKey}` (`production/backend/src/Modules/Ticketing.Payment/Api/SimulatedPayPalWebhookEndpoints.cs:48-60,66-137,161-172`). | Route omitted in production and disabled unless config enabled; non-loopback needs escape key. 403 loopback guard, 400 empty OrderId, unknown provider reference acknowledged as ignored. Mutation uses settlement service. |

## Luồng xử lý

Attempt routes lấy snapshot thanh toán từ Booking qua `IBookingPaymentState`, xác minh actor sở hữu order, idempotency và không có attempt đang mở; sau đó tạo `PaymentAttempt` pending và gọi provider để tạo checkout URL (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:284-399,427-497`). Webhook xác minh signature/provider, lưu khóa event để chống xử lý lặp và gọi `IPaymentSettlementService`. Comment yêu cầu mọi thay đổi trạng thái tiền (paid/refunded/late success) đi qua service này (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:28-32,711-810`). Admin reconcile truy vấn provider rồi chuyển kết quả đã xác minh cho cùng settlement service (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:142-216`); refund cũng gọi adapter rồi settlement. Settlement phối hợp cập nhật Booking và outbox. Transaction nội bộ thuộc service; HTTP tới provider không thể nằm trong cùng transaction database.

## Schema hiện hành

PaymentDbContext là chủ sở hữu bảng payment. Dấu ? là nullable; trạng thái/loại payment được lưu dạng chuỗi; số tiền lưu đơn vị nhỏ nhất bằng bigint. Đây là model hiện hành trong source, không phải truy vấn DB runtime (production/backend/src/Modules/Ticketing.Payment/Persistence/PaymentDbContext.cs:19-104).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, ràng buộc |
|---|---|---|
| **payment_attempts** | Id, OrderId, ActorId UUID; IdempotencyKey varchar(255); Provider varchar(32); ProviderReference varchar(100); ProviderRequestId varchar(255)?; ProviderTransactionReference varchar(100)?; ProviderApprovalUrl varchar(2048)?; AmountMinor bigint; Currency varchar(10); Status varchar(40) concurrency token; ExpiresAt, CreatedAt timestamptz; PaidAt/RefundedAt timestamptz?; RefundReason varchar(32)?; ReconciliationAttempts integer; NextReconciliationAt/LastReconciledAt timestamptz?; RequiresManualReview bool; ReconciliationNote varchar(500)? | PK Id; unique (ActorId,OrderId,IdempotencyKey) và ProviderReference; checks amount > 0, currency cho phép, status hợp lệ; OrderId là liên kết logic Booking (PaymentDbContext.cs:19-48). |
| **payment_exceptions** | Id, PaymentAttemptId UUID; Type varchar(80); IdempotencyKey/ProviderRequestId varchar(255)?; Reason varchar(1000)?; RefundReason varchar(32)?; AmountMinor bigint; ActualAmountMinor bigint?; ActualCurrency varchar(10)?; Provider varchar(32)?; ProviderReference varchar(100); ProviderEventKey varchar(255)?; CreatedBy varchar(100)?; ProviderRefundReference varchar(100)?; Status varchar(40); CreatedAt timestamptz; ReconciliationAttempts integer; NextReconciliationAt/LastReconciledAt timestamptz?; RequiresManualReview bool; ReconciliationNote varchar(500)?; ManualReviewAcknowledgedAt timestamptz?; ManualReviewAcknowledgedBy varchar(100)? | PK Id; FK tới attempt; unique attempt+type và idempotency variants; check số tiền không âm và status được phép (PaymentDbContext.cs:80-104). |
| **payment_provider_events** | Id UUID; ProviderEventKey varchar(255); ProviderReference string; EventType varchar(120)?; PaymentAttemptId UUID?; ResponseJson text; CreatedAt timestamptz | PK Id; unique ProviderEventKey để chống xử lý webhook trùng; attempt ID dùng correlate webhook tới payment attempt (PaymentDbContext.cs:73-78). |
| **provider_fee_records** | Id, PaymentAttemptId UUID; AmountMinor bigint?; Currency varchar(10); Status varchar(16); Source varchar(100)?; ReferenceId varchar(200)?; ReportedAt timestamptz? | PK Id; FK payment_attempts; unique một record/attempt; check Unknown không có fee và Reported/Reconciled phải có amount không âm/source/reference/time (PaymentEndpoints.cs:56-69; provider fee được tạo cùng attempt tại PaymentEndpoints.cs:355-360). |

PaymentAttempt.OrderId trỏ logic sang Booking.orders, không phải FK cross-context. Payment owner và đầy đủ property/index được mô tả tại PaymentDbContext cùng model snapshot.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    PAYMENT_ATTEMPTS ||--o{ PAYMENT_EXCEPTIONS : payment_attempt_id
    PAYMENT_ATTEMPTS ||--o| PROVIDER_FEE_RECORDS : payment_attempt_id_unique
    PAYMENT_ATTEMPTS {
        uuid id PK
        uuid order_id
        uuid actor_id
        string provider
        string provider_reference
        bigint amount_minor
        string currency
        string status
    }
    PAYMENT_EXCEPTIONS {
        uuid id PK
        uuid payment_attempt_id FK
        string type
        bigint amount_minor
        string status
    }
    PAYMENT_PROVIDER_EVENTS {
        uuid id PK
        string provider_event_key UK
        uuid payment_attempt_id
        string event_type
    }
    PROVIDER_FEE_RECORDS {
        uuid id PK
        uuid payment_attempt_id FK
        bigint amount_minor
        string status
    }
```

FK nội bộ được vẽ từ attempt tới exception/fee. `payment_provider_events.payment_attempt_id` và `payment_attempts.order_id` dùng để đối chiếu logic; mapping không khai báo FK tương ứng. Số tiền lưu bằng đơn vị nhỏ nhất (ví dụ xu/đồng), không lưu số thực.

### Diễn biến schema qua migrations

Migrations ở production/backend/src/Modules/Ticketing.Payment/Persistence/Migrations/; các mốc này cho biết bảng/cột/ràng buộc đã được thêm vào schema.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng Payment. **Sau:** tạo payment_attempts, payment_exceptions, payment_provider_events cùng khóa idempotency/index tra cứu ban đầu (20260912071237_InitialPaymentSchema.cs:14-93). |
| Unique exception và concurrency | **Trước:** exception có thể trùng loại trên cùng attempt; chưa đủ trường idempotency/reason và chưa phát hiện ghi đè status đồng thời. **Sau:** unique (PaymentAttemptId,Type), thêm khóa idempotency/reason, index tìm pending attempt và concurrency token/đường audit (20260914210000_UniquePaymentExceptions.cs:11-29; 20260915120000_PaymentAttemptConcurrencyAndRefundAudit.cs:11-52). |
| Provider refund/reconciliation | **Trước:** chưa lưu đủ định danh giao dịch/refund provider và lịch retry. **Sau:** thêm Provider/ProviderTransactionReference/ProviderRefundReference, retry counters, Next/LastReconciliation, note/manual-review flags và index provider/status/retry (20260915172205_AddPayPalProviderReferencesAndRefund.cs:13-28; 20260916120000_AddPaymentReconciliationMetadata.cs:16-55). |
| Checkout/webhook details | **Trước:** chưa có approval URL, thông tin amount mismatch và request ID để deduplicate refund. **Sau:** thêm ProviderApprovalUrl; ActualAmountMinor/ActualCurrency/CreatedBy/Provider/ProviderEventKey; thêm ProviderRequestId vào exception (20260927103340_AddPaymentAttemptApprovalUrl.cs:32-40; 20261010074517_AddPaymentAmountMismatchDetails.cs:13-54; 20261010112733_AddRefundProviderRequestId.cs:13-35). |
| Checkout/webhook persistence | **Trước:** attempt/provider event không lưu request ID để đối chiếu checkout và event type/attempt ID để correlate callback. **Sau:** thêm ProviderRequestId trên attempt và EventType/PaymentAttemptId trên provider events (20261010112304_PersistPayPalWebhookAndCheckoutKeys.cs:14-36). |
| Invariant tài chính | **Trước:** DB chưa chặn amount <= 0, currency lạ và status không thuộc tập cho phép. **Sau:** thêm check AmountMinor > 0, Currency ∈ VND/USD/EUR/GBP và status hợp lệ trên attempt/exception (20261010113347_EnforcePaymentAttemptInvariants.cs:15-31). |
| Provider fee và refund reason | **Trước:** chưa lưu refund reason/fee thực tế của provider. **Sau:** thêm RefundReason trên attempt/exception; tạo provider_fee_records với FK attempt, uniqueness và lookup index (20261015155314_AddProviderFeeAndRefundReason.cs:14-68). |
| Manual-review acknowledgement | **Trước:** exception không lưu ai/khi nào xác nhận đã xử lý thủ công. **Sau:** thêm ManualReviewAcknowledgedAt và ManualReviewAcknowledgedBy (20261017023256_AcknowledgePaymentManualReview.cs:14-29). |

## Thay đổi dữ liệu / transaction / side effect

| API flow | INSERT/UPDATE/DELETE và cột | Nguồn dữ liệu/điều kiện | Transaction/rollback |
|---|---|---|---|
| Create payment attempt | INSERT payment_attempts: OrderId, ActorId, IdempotencyKey, Provider, ProviderReference, AmountMinor, Currency, Status=Pending, ExpiresAt, CreatedAt. INSERT provider_fee_records với Status=Unknown | Amount/currency/expiry đọc từ Booking order; actor và idempotency key từ caller; provider reference sinh server-side; chặn nếu order không payable hoặc có pending attempt (PaymentEndpoints.cs:340-363). | Unique index chặn race; khi insert conflict service đọc lại attempt để xử lý idempotency. Provider checkout/network call không nằm trong transaction DB. |
| Provider checkout/capture | UPDATE attempt với ProviderRequestId, ProviderTransactionReference, ProviderApprovalUrl; settlement đổi attempt/order state | Provider response đã verify; URL/reference đến từ provider; không lưu URL trước khi order và provider checks hợp lệ (PaymentEndpoints.cs:392-395; các nhánh capture/return trong cùng PaymentEndpoints). | Network call có thể thành công dù DB commit thất bại; trạng thái không chắc chắn được giữ cho reconciliation, không thể rollback provider. |
| Webhook đã verify | INSERT payment_provider_events: event key/type/reference/attempt/response JSON; nếu cần review INSERT/UPDATE payment_exceptions fields ActualAmountMinor/ActualCurrency/Reason/RequiresManualReview/ReconciliationNote và attempt review flag | Provider event payload sau signature/identity validation; unique ProviderEventKey chống duplicate (PaymentEndpoints.cs:881-929). | SaveChanges xử lý duplicate-key race bằng reread; settlement service mở UoW/transaction cho payment, order, exception và outbox. |
| Settlement thành công | UPDATE payment_attempts.Status=Paid, PaidAt, reconciliation fields; UPDATE Booking order paid/hold state; có thể UPDATE exception và INSERT transactional outbox | Verified provider/manual settlement result; chỉ khi inventory sell/hold check thành công; amount/currency mismatch đi nhánh exception manual review thay vì Paid (PaymentSettlementService.cs:280-303,620-667). | Inventory sale, Booking update, payment update và outbox commit cùng UoW; lỗi trước commit rollback/savepoint; external capture/refund không đảo ngược bởi rollback. |
| Refund/reconciliation | UPDATE attempt/exception status, provider refs, retry counters/NextReconciliationAt/LastReconciledAt/review fields | Provider result + refund reason; idempotency/provider request key chống gửi/ghi lặp (PaymentSettlementService.cs:326-382,410-547,635-757). | DB transitions transactional; provider refund/reconcile call là external effect ngoài rollback. |
| Manual review acknowledgement | UPDATE payment_exceptions.ManualReviewAcknowledgedAt/By | Actor và server time; chỉ pending exception có quyền admin; sau đó audit riêng (PaymentEndpoints.cs:222-248). | Audit và entity update không được chứng minh atomic. |
| Daily report | SELECT/GROUP BY payment attempts | UTC half-open date range; read-only (PaymentEndpoints.cs:257-281). | Không ghi DB. |

Settlement phát outbox event trong cùng transaction (PaymentSettlementService.cs:288-303). Gửi provider, truy vấn provider, webhook delivery và email/retry phụ thuộc runtime/config; SQL rollback không thể thu hồi hành động provider đã hoàn thành.

## Chưa rõ

Actual webhook signature verification keys, provider timeout/retry policy and refund availability depend on configured adapter/runtime. The sandbox simulator path is absent in Production (`production/backend/src/Modules/Ticketing.Payment/Api/SimulatedPayPalWebhookEndpoints.cs:56-60`); this was not runtime-probed. Exact every-column schema remains in PaymentDbContext snapshot and migration history.


