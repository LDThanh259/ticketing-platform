# UC18-02 — Đối soát ngoại lệ với provider

## 1. Tóm tắt chức năng

Admin tài chính yêu cầu backend truy vấn trạng thái payment trực tiếp từ provider cho một ngoại lệ đang cần review thủ công. API xác minh exception/attempt còn phù hợp, giới hạn thời gian gọi provider, kiểm tra provider reference và ghi audit trước khi áp dụng kết quả. Nếu provider xác nhận thành công, settlement xác minh tiền và trạng thái Booking rồi cập nhật payment, order/inventory và outbox trong transaction có row lock; nếu provider xác nhận không capture cho loại ngoại lệ được phép, attempt được hết hạn và exception được resolve trong transaction. Các trạng thái khác không tự kết luận tài chính và vẫn cần review.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC18-02 |
| Name | Đối soát ngoại lệ với provider |
| Description | Query trạng thái giao dịch với provider rồi áp transition đã xác minh khi điều kiện cho phép. |
| Actors | Admin tài chính đã xác thực, MFA step-up và có quyền `financial.payments.review.global`. |
| Priority | Must have |
| Trigger | POST `/api/admin/payment-exceptions/{id:guid}/reconcile` |
| Preconditions | Exception tồn tại, Pending, cần manual review; type là `PaymentRequiresManualReview` hoặc `AmountMismatch`; provider cấu hình khớp provider của attempt. |
| Postconditions | Trả providerStatus/outcome/detail; transition tài chính chỉ xảy ra sau khi provider reference và các invariant settlement được xác minh. |
| Basic flow | Đọc exception và attempt → kiểm tra trạng thái/type/provider → query provider có timeout → kiểm tra reference → ghi audit → gọi settlement thành công hoặc không capture nếu đủ điều kiện → trả kết quả. |
| Alternative flow | Provider Succeeded áp dụng verified success; Provider Failed chỉ áp dụng verified failure cho type `PaymentRequiresManualReview`; Pending/Unknown hoặc Failed của `AmountMismatch` giữ nguyên review. |
| Exception flow | 404 không có exception; 409 exception không còn review, cần refund review, provider không khả dụng hoặc reference mismatch; 502 lỗi/timeout provider query. |
| Business rules | Query chỉ dùng ProviderReference đã lưu. `AmountMismatch` không được tự resolve thành payment failure. Verified success phải qua settlement, gồm kiểm tra amount/currency, order, hold/inventory và xử lý late success. |
| Non-functional requirements | Route yêu cầu MFA đặc quyền; provider query có timeout cấu hình; settlement transaction khóa attempt/order/hold theo thứ tự của service và phát outbox trong cùng transaction. |

## 3. Sequence diagram

![UC18-02 — Đối soát ngoại lệ với provider](../diagrams/sequence/by-usecase/seq-UC18-02.png)

File chỉnh sửa: [seq-UC18-02.drawio](../diagrams/sequence/by-usecase/seq-UC18-02.drawio).

## 4. Bảng dữ liệu liên quan

### payment_exceptions — ngoại lệ được reconcile

`AsNoTracking` materialize entity đầy đủ trước khi gọi provider; settlement tiếp tục đọc/ghi entity này.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| PaymentAttemptId | uuid | NOT NULL; liên kết logic sang payment_attempts, không FK |
| Type | varchar(80) | NOT NULL; chỉ cho phép hai type nêu trên ở endpoint |
| IdempotencyKey, ProviderRequestId | varchar(255) NULL | Khóa refund/request nếu có |
| Reason | varchar(1000) NULL | Nội dung exception |
| RefundReason | varchar(32) NULL | Enum refund nếu có |
| AmountMinor | bigint | NOT NULL; CHECK >= 0 |
| ActualAmountMinor | bigint NULL | CHECK >= 0 nếu có |
| ActualCurrency | varchar(10) NULL | Tiền provider báo |
| Provider | varchar(32) NULL | Provider exception nếu có |
| ProviderReference | varchar(100) | NOT NULL; phải khớp attempt |
| ProviderEventKey | varchar(255) NULL | Khóa event nếu có |
| CreatedBy | varchar(100) NULL | Người/tác nhân tạo |
| ProviderRefundReference | varchar(100) NULL | Reference refund nếu có |
| Status | varchar(40) | NOT NULL; CHECK Pending/Resolved/Refunded; concurrency token |
| CreatedAt | timestamptz | NOT NULL |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| NextReconciliationAt, LastReconciledAt | timestamptz NULL | Lịch sử reconcile |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Ghi chú reconcile |
| ManualReviewAcknowledgedAt | timestamptz NULL | Mốc acknowledgement |
| ManualReviewAcknowledgedBy | varchar(100) NULL | User ID dạng chuỗi |
| Indexes | — | UNIQUE (PaymentAttemptId, Type); UNIQUE (PaymentAttemptId, Type, IdempotencyKey); index (Type, Status, CreatedAt) |

### payment_attempts — giao dịch được hỏi và settlement

ORM materialize entity đầy đủ trong endpoint và settlement.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; row lock `FOR UPDATE` trong settlement |
| OrderId, ActorId | uuid | NOT NULL; ID liên module, không FK được cấu hình |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL |
| ProviderReference | varchar(100) | NOT NULL; UNIQUE; đối chiếu với provider |
| ProviderRequestId | varchar(255) NULL | Request key provider |
| ProviderTransactionReference | varchar(100) NULL | Capture reference |
| ProviderApprovalUrl | varchar(2048) NULL | Approval URL nếu có |
| AmountMinor | bigint | NOT NULL; CHECK > 0 |
| Currency | varchar(10) | NOT NULL; CHECK theo currency catalog hiện hành |
| Status | varchar(40) | NOT NULL; CHECK enum; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt | timestamptz NULL | Mốc trạng thái |
| RefundReason | varchar(32) NULL | Enum refund |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| NextReconciliationAt, LastReconciledAt | timestamptz NULL | Lịch reconcile |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Ghi chú |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); unique partial OrderId cho Pending/UnknownPendingReconciliation và cho Paid |

### Dữ liệu settlement liên module

- `orders`: Booking contract khóa order và đọc `Id`, `HoldId`, `ActorId`, `Status`, `ExpiresAt`, `BuyerTotalMinor`, `Currency`; success có thể đổi `Status`, `PaidAt` và liên kết hold. Bảng có UNIQUE `HoldId` và FK tới `holds`/`fee_policies`. Các cột entity còn lại được ORM materialize; mô tả đầy đủ nằm ở báo cáo UC12-01.
- `holds`, `hold_items` và inventory reservation tables: settlement khóa hold, đọc ActorId/Status/Items (`InventoryUnitId`, `BucketId`, `Quantity`) và gọi Inventory contract để MarkSold. Mapping/constraints vật lý do module sở hữu; chi tiết schema ngoài contract **Cần xác nhận**.
- `outbox_messages`: success ghi `payment.confirmed` trong cùng transaction. Cột ghi gồm Id, AggregateType, AggregateId, EventType, PayloadJson, OccurredAt, PublishedAt, Attempts, NextAttemptAt, LastError, CorrelationId; PK Id, chưa xác định FK.
- `audit_logs`: endpoint ghi action `payment.manual_review.provider_query`; schema gồm id UUID PK, actor_user_id UUID nullable FK users ON DELETE SET NULL, action text, target_type/target_id/metadata_json/ip_address/user_agent nullable, created_at timestamptz và index theo actor/time. Audit được ghi trước transition, không cùng transaction settlement.

Quan hệ Payment exception/attempt là logic, không FK. Settlement liên module dùng contracts và transaction chung để đồng bộ Payment, Booking, Inventory và outbox.

## 5. Mapping hành động người dùng và database

### 5.1 Reconcile exception → POST `/api/admin/payment-exceptions/{id:guid}/reconcile`

- Handler: `PaymentEndpoints.ReconcileManualReview`.
- Access: authenticated + `PrivilegedMfa` + `financial.payments.review.global`.
- Request: route `id` là exception UUID; không có body.
- Response: 200 `{ providerStatus, outcome, detail }`.
- Errors: 404 exception không tồn tại; 409 `payment_exception_not_in_manual_review`, `payment_exception_requires_refund_review`, `payment_provider_query_unavailable`, `provider_reference_mismatch`; 502 `payment_provider_query_failed`.
- Trình tự: `SELECT` exception join attempt; kiểm tra Pending/review/type/provider; gọi `QueryPaymentAsync(ProviderReference)` với timeout; so sánh provider reference chính xác; ghi audit; tùy status gọi settlement. Status khác giữ exception nguyên trạng.

~~~sql
-- Đọc projection/entity trước provider query.
SELECT e.*, a.*
FROM payment_exceptions e
JOIN payment_attempts a ON a."Id" = e."PaymentAttemptId"
WHERE e."Id" = @exceptionId;
~~~

- Settlement khi Succeeded: mở cross-module transaction; đọc attempt ID của exception, khóa `payment_attempts` bằng `FOR UPDATE`, sau đó khóa/reload attempt; xác minh reference, amount/currency, order và hold; nếu order còn bán được thì cập nhật attempt/order/hold/inventory và ghi `payment.confirmed` outbox; nếu late success thì giữ không bán inventory và tạo nhánh refund pending. Commit toàn bộ. Lỗi invariant/DB rollback transaction.
- Settlement khi Failed và type `PaymentRequiresManualReview`: transaction khóa attempt rồi exception; xác minh cả hai reference, trạng thái Pending, không có exception Pending khác; cập nhật attempt `Expired`, xóa lịch reconcile, clear manual-review flag và ghi note; resolve các exception manual-review Pending rồi commit. Điều kiện không đạt rollback.

~~~sql
-- SQL tương đương minh họa cho verified failure; verified success dùng thêm Booking/Inventory.
BEGIN;
SELECT "Id" FROM payment_attempts WHERE "Id" = @attemptId FOR UPDATE;
SELECT "Id" FROM payment_exceptions WHERE "Id" = @exceptionId FOR UPDATE;
UPDATE payment_attempts
SET "Status" = 'Expired', "NextReconciliationAt" = NULL,
    "RequiresManualReview" = FALSE,
    "ReconciliationNote" = 'provider_reports_no_capture_confirmed',
    "LastReconciledAt" = @databaseNow
WHERE "Id" = @attemptId;
UPDATE payment_exceptions
SET "Status" = 'Resolved', "RequiresManualReview" = FALSE,
    "NextReconciliationAt" = NULL, "LastReconciledAt" = @databaseNow
WHERE "PaymentAttemptId" = @attemptId AND "Type" = 'PaymentRequiresManualReview'
  AND "Status" = 'Pending';
COMMIT;
~~~

- Transaction/lock/rollback: provider query và audit diễn ra trước transaction settlement. Settlement sở hữu transaction, row lock và rollback; route không tự mở transaction cho bước query.
