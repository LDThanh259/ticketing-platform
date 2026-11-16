# UC12-05 — Tiếp nhận và xác minh webhook PayPal

## 1. Tóm tắt chức năng

PayPal gửi webhook để báo capture, order approval, reversal hoặc dispute. Backend giới hạn body 64 KiB, kiểm tra envelope/header và nhờ PayPal adapter xác minh chữ ký trước khi tra attempt hoặc ghi event. Capture success đi qua settlement service; approval event có thể kích hoạt capture rồi query lại provider; reversal/dispute tạo exception manual review. Event key unique và transaction settlement ngăn webhook lặp làm bán vé hoặc phát outbox lần hai.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-05 |
| Name | Tiếp nhận và xác minh webhook PayPal |
| Description | Verify PayPal webhook, deduplicate event và cập nhật payment qua settlement. |
| Actors | PayPal. |
| Priority | Must have |
| Trigger | POST /api/payments/webhooks/paypal |
| Preconditions | Body JSON hợp lệ <=64 KiB; header đúng cấu hình PayPal; chữ ký provider verify được; event key/event type hợp lệ. |
| Postconditions | Event được giữ lại; capture success được settle; event reversal/dispute được đưa vào manual review; event lặp không áp dụng state lần hai. |
| Basic flow | Read body có giới hạn → validate envelope/headers → verify provider signature → tìm attempt → phân loại event → persist event và gọi settlement/capture khi cần. |
| Alternative flow | Event không làm đổi payment state vẫn được lưu và trả stored; approval capture pending trả capture_pending. |
| Exception flow | 413 body quá lớn; 400 webhook/signature không hợp lệ; 503 provider adapter sai; 500 event đã verify nhưng không có attempt. |
| Business rules | Chỉ webhook đã verify được dùng; PAYMENT.CAPTURE.COMPLETED phải có Status Succeeded; capture Paid chỉ sau verify amount/currency/reference; PayPal Paid cần capture reference. |
| Non-functional requirements | Rate limit theo IP; giới hạn body khi Content-Length thiếu; dedup theo provider event ID; transaction dùng row lock cho settlement. |

## 3. Sequence diagram

![UC12-05 — Tiếp nhận và xác minh webhook PayPal](../diagrams/sequence/by-usecase/seq-UC12-05.png)

File chỉnh sửa: [seq-UC12-05.drawio](../diagrams/sequence/by-usecase/seq-UC12-05.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — entity đầy đủ dùng trong settlement

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| OrderId, ActorId | uuid | NOT NULL; ID liên module, không FK |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL |
| ProviderReference | varchar(100) | NOT NULL; UNIQUE |
| ProviderRequestId | varchar(255) NULL | Request id checkout |
| ProviderTransactionReference | varchar(100) NULL | Capture reference |
| ProviderApprovalUrl | varchar(2048) NULL | Buyer approval URL |
| AmountMinor | bigint | NOT NULL; CHECK > 0 |
| Currency | varchar(10) | NOT NULL; CHECK supported currency |
| Status | varchar(40) | NOT NULL; CHECK enum; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt, NextReconciliationAt, LastReconciledAt | timestamptz NULL | State/reconciliation time |
| RefundReason | varchar(32) NULL | Enum string |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Note an toàn |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); UNIQUE partial order cho unresolved và Paid |

### payment_provider_events — event đã verify

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| ProviderEventKey | varchar(255) | NOT NULL; UNIQUE; PayPal được prefix paypal: |
| ProviderReference | text | NOT NULL |
| EventType | varchar(120) NULL | Event type |
| PaymentAttemptId | uuid NULL | Logical association; không FK |
| ResponseJson | text | JSON đã chuẩn hóa; event thông thường giữ event type/reference/transaction/amount/currency/status |
| CreatedAt | timestamptz | NOT NULL |

### payment_exceptions — event cần operator review

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id, PaymentAttemptId | uuid | Id PK; PaymentAttemptId NOT NULL, không FK |
| Type | varchar(80) | NOT NULL; nhóm event review |
| IdempotencyKey, ProviderRequestId | varchar(255) NULL | Retry metadata |
| Reason | varchar(1000) NULL | Note event |
| RefundReason | varchar(32) NULL | Enum string |
| AmountMinor | bigint | NOT NULL; CHECK >= 0 |
| ActualAmountMinor | bigint NULL | CHECK NULL hoặc >= 0 |
| ActualCurrency | varchar(10) NULL | Currency provider |
| Provider | varchar(32) NULL | Provider name |
| ProviderReference | varchar(100) | NOT NULL |
| ProviderEventKey | varchar(255) NULL | Key sự kiện |
| CreatedBy | varchar(100) NULL | Nguồn tạo |
| ProviderRefundReference | varchar(100) NULL | Refund reference |
| Status | varchar(40) | NOT NULL; CHECK Pending/Resolved/Refunded; concurrency token |
| CreatedAt, NextReconciliationAt, LastReconciledAt | timestamptz | CreatedAt NOT NULL; reconciliation time nullable |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Note |
| ManualReviewAcknowledgedAt | timestamptz NULL | Operator acknowledgement time |
| ManualReviewAcknowledgedBy | varchar(100) NULL | Operator user ID |
| Indexes | — | UNIQUE (PaymentAttemptId, Type); UNIQUE (PaymentAttemptId, Type, IdempotencyKey); index (Type, Status, CreatedAt) |

Khi settlement thành công, service còn thay đổi Booking order/hold và Inventory seat/GA qua contracts; outbox payment.confirmed được ghi cùng cross-module transaction. PaymentEvent.PaymentAttemptId và OrderId là ID liên module, không tạo FK payment → order.

## 5. Mapping hành động người dùng và database

### 5.1 Verify PayPal webhook → POST /api/payments/webhooks/paypal

- Handler: PaymentEndpoints.PayPalWebhook.
- Access: Không RequireAuthorization; áp rate limit paypal-webhook-ip.
- Request: Raw PayPal JSON body và transmission headers; body tối đa 64 KiB.
- Response: 200 status settled/duplicate/already resolved/manual_review/stored/capture_pending; lỗi body/signature/provider theo HTTP status.
- Errors: 413 body quá lớn; 400 invalid_paypal_webhook hoặc invalid_paypal_signature; 503 provider không phải PayPal; 500 event đã verify không khớp attempt.
- Trình tự: đọc stream với hard limit; validate JSON envelope và header; gọi VerifyWebhookAsync; SELECT attempt theo ProviderReference, fallback ProviderTransactionReference. Capture completed gọi settlement với event key paypal:{ProviderEventKey}. Event khác được INSERT vào payment_provider_events; event thuộc loại review upsert payment_exceptions theo PaymentAttemptId + Type và bật manual review trên exception/attempt. CHECKOUT.ORDER.APPROVED tiếp tục provider capture và query, rồi mới settlement.

~~~sql
SELECT *
FROM payment_attempts
WHERE "Provider"='PayPal' AND "ProviderReference"=@providerReference;

SELECT *
FROM payment_attempts
WHERE "Provider"='PayPal' AND "ProviderTransactionReference"=@transactionReference;

-- Event không settle trực tiếp; dedup bằng unique ProviderEventKey.
INSERT INTO payment_provider_events
    ("Id","ProviderEventKey","ProviderReference","EventType","PaymentAttemptId","ResponseJson","CreatedAt")
VALUES (@id,@eventKey,@reference,@eventType,@attemptId,@normalizedJson,now());

-- Với event reversal/dispute cần operator review, các giá trị đến từ verified webhook.
UPDATE payment_exceptions
SET "ProviderEventKey"=@eventKey,"ActualAmountMinor"=@amountMinor,
    "ActualCurrency"=@currency,"Reason"=@reason,
    "RequiresManualReview"=TRUE,"ReconciliationNote"='provider_event_requires_operator_review'
WHERE "PaymentAttemptId"=@attemptId AND "Type"=@reviewType;
~~~

- Transaction/lock/rollback: PersistVerifiedPayPalEventAsync lưu event và exception trong một SaveChanges; unique provider event key xử lý race, nếu save trùng thì clear tracker và kiểm tra winner. Capture completed giao dịch cho settlement service: service BEGIN, khóa attempt FOR UPDATE, reserve event key, kiểm money/reference, khóa order/hold và bán inventory; chỉ commit Paid + outbox khi đủ invariant. Event không được xác minh thì không có DML.
