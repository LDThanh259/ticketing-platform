# UC12-02 — Tiếp nhận và xác minh IPN VNPAY

## 1. Tóm tắt chức năng

VNPAY gọi IPN để báo kết quả giao dịch. Backend kiểm tra chữ ký, merchant, provider reference, amount và currency trước khi xử lý; IPN thất bại được ACK và deduplicate nhưng không tự đánh dấu payment thất bại. IPN thành công chuyển sang PaymentSettlementService để khóa attempt/order/hold, xác minh lại money và bán inventory trong cùng cross-module transaction. Nếu order hoặc inventory không còn đủ điều kiện, luồng giữ bằng chứng provider và chuyển xử lý late success/manual review thay vì bán sai vé.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-02 |
| Name | Tiếp nhận và xác minh IPN VNPAY |
| Description | Xác minh chữ ký IPN và áp dụng kết quả thanh toán đã kiểm chứng. |
| Actors | VNPAY. |
| Priority | Must have |
| Trigger | GET hoặc POST /api/payments/webhooks/vnpay/ipn |
| Preconditions | Route VNPAY được bật; request có chữ ký hợp lệ; reference khớp attempt; merchant, amount và currency chính xác. |
| Postconditions | Success hợp lệ có thể chuyển attempt/order sang Paid và ghi outbox; IPN thất bại được ghi dedup nhưng không đổi trạng thái tài chính. |
| Basic flow | Verify signature → tìm attempt → kiểm merchant/amount/currency → tạo event key → gọi settlement nếu response code success; nếu provider báo thất bại thì ghi event và ACK. |
| Alternative flow | Event thành công trùng key trả outcome Duplicate; IPN thất bại trùng key trả response đã lưu. |
| Exception flow | Sai signature RspCode 97; thiếu dữ liệu/order RspCode 01; amount sai RspCode 04; inventory unavailable RspCode 99; order không tồn tại RspCode 01. |
| Business rules | VNPAY vnp_Amount phải bằng AmountMinor × 100; Currency phải khớp attempt; response code khác 00 không được đặt PaymentStatus.Failed. |
| Non-functional requirements | Unique ProviderEventKey chống xử lý lặp; settlement dùng FOR UPDATE và shared transaction; transaction lỗi rollback các thay đổi nghiệp vụ. |

## 3. Sequence diagram

![UC12-02 — Tiếp nhận và xác minh IPN VNPAY](../diagrams/sequence/by-usecase/seq-UC12-02.png)

File chỉnh sửa: [seq-UC12-02.drawio](../diagrams/sequence/by-usecase/seq-UC12-02.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — attempt được xác minh và settle

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| OrderId, ActorId | uuid | NOT NULL; ID liên module, không FK |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL |
| ProviderReference | varchar(100) | NOT NULL; UNIQUE |
| ProviderRequestId | varchar(255) NULL | Provider request id |
| ProviderTransactionReference | varchar(100) NULL | VNPAY transaction no |
| ProviderApprovalUrl | varchar(2048) NULL | URL approval PayPal |
| AmountMinor | bigint | NOT NULL; CHECK > 0 |
| Currency | varchar(10) | NOT NULL; CHECK currency được hỗ trợ |
| Status | varchar(40) | NOT NULL; CHECK PaymentStatus; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt, NextReconciliationAt, LastReconciledAt | timestamptz NULL | Financial/reconciliation time |
| RefundReason | varchar(32) NULL | Enum string |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Note vận hành |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey), UNIQUE ProviderReference, (OrderId, Status), (Provider, Status, NextReconciliationAt), UNIQUE partial theo OrderId cho unresolved và Paid |

### payment_provider_events — dedup provider event

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| ProviderEventKey | varchar(255) | NOT NULL; UNIQUE |
| ProviderReference | text | NOT NULL |
| EventType | varchar(120) NULL | Event type nếu có |
| PaymentAttemptId | uuid NULL | ID liên kết logic; không FK được cấu hình |
| ResponseJson | text | JSON response đã được chuẩn hóa; không lưu secret |
| CreatedAt | timestamptz | NOT NULL |

### payment_exceptions — discrepancy nếu provider success không thể settle

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id, PaymentAttemptId | uuid | Id là PK; PaymentAttemptId NOT NULL, không khai báo FK |
| Type | varchar(80) | NOT NULL |
| IdempotencyKey, ProviderRequestId | varchar(255) NULL | Idempotency và provider request |
| Reason | varchar(1000) NULL | Lý do an toàn |
| RefundReason | varchar(32) NULL | Enum string |
| AmountMinor | bigint | NOT NULL; CHECK >= 0 |
| ActualAmountMinor | bigint NULL | CHECK NULL hoặc >= 0 |
| ActualCurrency | varchar(10) NULL | Provider currency |
| Provider | varchar(32) NULL | Provider name |
| ProviderReference | varchar(100) | NOT NULL |
| ProviderEventKey | varchar(255) NULL | Dedup event |
| CreatedBy | varchar(100) NULL | Nguồn xử lý |
| ProviderRefundReference | varchar(100) NULL | Refund reference |
| Status | varchar(40) | NOT NULL; CHECK Pending/Resolved/Refunded; concurrency token |
| CreatedAt, NextReconciliationAt, LastReconciledAt | timestamptz | CreatedAt NOT NULL; hai thời điểm sau nullable |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Note |
| ManualReviewAcknowledgedAt | timestamptz NULL | Thời điểm operator acknowledge |
| ManualReviewAcknowledgedBy | varchar(100) NULL | User ID dạng text |
| Indexes | — | UNIQUE (PaymentAttemptId, Type); UNIQUE (PaymentAttemptId, Type, IdempotencyKey); index (Type, Status, CreatedAt) |

### outbox_messages — phát payment.confirmed sau settle

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| aggregate_type, aggregate_id, event_type | text | NOT NULL; payment, attempt ID và payment.confirmed |
| payload_json | jsonb | NOT NULL; attemptId/orderId |
| occurred_at, next_attempt_at | timestamptz | NOT NULL; khởi tạo bằng now() |
| published_at, last_error, correlation_id | timestamptz, text, text | NULL khi mới ghi |
| attempts | integer | NOT NULL; khởi tạo 0 |

Settlement còn gọi Booking và Inventory contracts: khóa orders/holds/hold_items, cập nhật order Paid và hold Converted, bán inventory_units hoặc giảm inventory_buckets/đóng inventory_bucket_holds. Các ID liên module không được tạo FK từ payment_attempts.

## 5. Mapping hành động người dùng và database

### 5.1 Xác minh IPN VNPAY → GET/POST /api/payments/webhooks/vnpay/ipn

- Handler: PaymentEndpoints.VnpayIpn. Không yêu cầu user authorization; route chỉ map khi Payment:Vnpay:Enabled=true.
- Request: VNPAY gửi query parameters gồm vnp_SecureHash, vnp_TxnRef, vnp_Amount, vnp_TmnCode, vnp_CurrCode, vnp_TransactionNo và vnp_ResponseCode.
- Response: JSON { RspCode, Message }; RspCode 00 là ACK.
- Đọc/ghi theo thứ tự: kiểm chữ ký trên các trường vnp_; SELECT attempt theo ProviderReference; kiểm MerchantCode và amount x100/currency; tạo event key reference:transactionNo:responseCode. Với response code khác 00, mở transaction, SELECT provider event key; event đã có thì rollback transaction rỗng và trả response đã lưu; chưa có thì INSERT event và commit. Với success gọi ApplyVerifiedPaymentSuccessAsync.

~~~sql
SELECT *
FROM payment_attempts
WHERE "ProviderReference"=@reference;

-- Nhánh provider báo thất bại: transaction riêng để deduplicate, không đổi payment status.
SELECT *
FROM payment_provider_events
WHERE "ProviderEventKey"=@eventKey;

INSERT INTO payment_provider_events
    ("Id","ProviderEventKey","ProviderReference","ResponseJson","CreatedAt")
VALUES (@id,@eventKey,@reference,@ackJson,now());

-- Settlement thành công: attempt và provider event được khóa trong cùng transaction.
SELECT "Id" FROM payment_attempts WHERE "Id"=@attemptId FOR UPDATE;
INSERT INTO payment_provider_events
    ("Id","ProviderEventKey","ProviderReference","EventType","PaymentAttemptId","CreatedAt")
VALUES (@id,@eventKey,@reference,NULL,@attemptId,@dbNow);
~~~

- Settlement transaction/rollback: khóa payment_attempts, reload entity sau lock, kiểm reference và money; dedup event dựa unique key. Khóa Booking order/hold rồi gọi Inventory.MarkSold; lỗi inventory ownership rollback về savepoint trước khi lưu late-success refund pending, còn lỗi DB không retryable rollback toàn unit of work. Thành công ghi Paid/PaidAt, mark order Paid/hold Converted, ghi payment.confirmed vào outbox rồi commit. IPN failure chỉ ghi event và không đổi financial status.
