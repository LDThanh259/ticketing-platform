# UC18-04 — Yêu cầu hoàn toàn bộ giao dịch

## 1. Tóm tắt chức năng

Admin tài chính yêu cầu hoàn toàn bộ payment đã Paid hoặc đang chờ reconcile, với Idempotency-Key và lý do phân loại bắt buộc. Backend chặn payout đã xác nhận và ticket đã check-in trừ khi admin cung cấp override có lý do; sau đó tạo một refund exception duy nhất, đánh dấu order RefundPending và ghi outbox. Transaction relational khóa payment attempt và Booking order để tránh race với payout; provider được gọi sau commit, ngoài transaction, bằng request ID ổn định. Chỉ khi provider xác nhận reference, số tiền và currency hợp lệ thì settlement mới chuyển attempt/exception sang Refunded và ghi `payment.refunded`.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC18-04 |
| Name | Yêu cầu hoàn toàn bộ giao dịch |
| Description | Tạo yêu cầu refund toàn bộ amount của payment, gửi provider và theo dõi kết quả chưa xác nhận. |
| Actors | Admin có quyền refund, đã xác thực và MFA step-up. |
| Priority | Must have |
| Trigger | POST `/api/admin/payments/{id:guid}/refunds` |
| Preconditions | PaymentAttempt tồn tại, status Paid hoặc UnknownPendingReconciliation; provider khớp adapter; payout chưa xác nhận. Header Idempotency-Key dài 1–255; reason và refundReason hợp lệ. |
| Postconditions | Có refund exception Pending và outbox refund_requested; sau xác nhận verified, attempt và exception chuyển Refunded, order được cập nhật theo Booking settlement. |
| Basic flow | Validate request → kiểm tra attempt/payout/replay/ticket check-in → mở UoW → lock attempt/order, recheck → tạo exception, đánh order RefundPending, ghi outbox và commit → audit → gọi provider ngoài transaction → lưu reference hoặc schedule reconcile → settle chỉ khi verified success. |
| Alternative flow | Replay cùng key trả kết quả cũ; logical refund đã tồn tại trả Accepted; không có capture reference chuyển manual review; provider pending/timeout để UnknownPendingReconciliation cho worker xử lý. |
| Exception flow | 400 key/lý do/category/override không hợp lệ; 404 attempt/order không tồn tại; 409 payout đã confirmed, payment không refundable, provider không hỗ trợ, có ticket check-in cần override; provider uncertainty không bị báo Refunded. |
| Business rules | Chỉ refund toàn bộ attempt amount; một logical refund cho mỗi attempt được bảo vệ bởi unique (PaymentAttemptId, Type); Idempotency-Key của caller dùng cho replay, ProviderRequestId `refund-{exceptionId:N}` dùng gọi provider; tiền trả về phải khớp attempt/exception và order total theo settlement. |
| Non-functional requirements | Privileged MFA và permission `financial.payments.refund.global`; request provider ngoài transaction để không giữ lock trong network call; outbox cùng transaction với tạo refund request; audit ghi lại override và outcome. |

## 3. Sequence diagram

![UC18-04 — Yêu cầu hoàn toàn bộ giao dịch](../diagrams/sequence/by-usecase/seq-UC18-04.png)

File chỉnh sửa: [seq-UC18-04.drawio](../diagrams/sequence/by-usecase/seq-UC18-04.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — giao dịch được refund

EF tải entity đầy đủ; các trường được cập nhật là RefundReason, Status, RefundedAt, NextReconciliationAt, RequiresManualReview, ReconciliationNote và LastReconciledAt.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; row lock `FOR UPDATE` |
| OrderId, ActorId | uuid | NOT NULL; liên kết liên module, không FK |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL |
| ProviderReference | varchar(100) | NOT NULL; UNIQUE |
| ProviderRequestId | varchar(255) NULL | Request ID provider |
| ProviderTransactionReference | varchar(100) NULL | Capture reference dùng tạo refund |
| ProviderApprovalUrl | varchar(2048) NULL | Approval URL |
| AmountMinor | bigint | NOT NULL; CHECK > 0; số tiền hoàn toàn bộ |
| Currency | varchar(10) | NOT NULL; CHECK currency catalog |
| Status | varchar(40) | NOT NULL; CHECK enum; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt | timestamptz NULL | Thời điểm thanh toán/refund |
| RefundReason | varchar(32) NULL | Cột được set khi tạo yêu cầu |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| NextReconciliationAt, LastReconciledAt | timestamptz NULL | Lịch sử reconcile |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Lý do review/reconcile |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); unique partial OrderId cho Pending/UnknownPendingReconciliation và cho Paid |

### payment_exceptions — logical refund và tiến trình provider

EF tải entity đầy đủ khi đọc refund/replay; bảng insert exception Pending và cập nhật các trường reconciliation/provider sau call.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; tạo ProviderRequestId ổn định |
| PaymentAttemptId | uuid | NOT NULL; liên kết logic, không FK |
| Type | varchar(80) | NOT NULL; `RefundPendingProviderConfirmation` |
| IdempotencyKey, ProviderRequestId | varchar(255) NULL | Caller replay key / provider request key |
| Reason | varchar(1000) NULL | Lý do đã trim |
| RefundReason | varchar(32) NULL | Enum bắt buộc |
| AmountMinor | bigint | NOT NULL; CHECK >= 0; bằng attempt amount |
| ActualAmountMinor | bigint NULL | CHECK >= 0 nếu có |
| ActualCurrency | varchar(10) NULL | Actual currency nếu reconcile ghi nhận |
| Provider | varchar(32) NULL | Provider |
| ProviderReference | varchar(100) | NOT NULL |
| ProviderEventKey | varchar(255) NULL | Provider event nếu có |
| CreatedBy | varchar(100) NULL | User ID dạng chuỗi |
| ProviderRefundReference | varchar(100) NULL | Provider refund reference |
| Status | varchar(40) | NOT NULL; CHECK Pending/Resolved/Refunded; concurrency token |
| CreatedAt | timestamptz | NOT NULL |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| NextReconciliationAt, LastReconciledAt | timestamptz NULL | Lịch reconcile |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Ghi chú |
| ManualReviewAcknowledgedAt | timestamptz NULL | Acknowledgement |
| ManualReviewAcknowledgedBy | varchar(100) NULL | User ID |
| Indexes | — | UNIQUE (PaymentAttemptId, Type); UNIQUE (PaymentAttemptId, Type, IdempotencyKey); index (Type, Status, CreatedAt) |

### orders — bảo vệ payout và trạng thái refund

Booking materialize Order đầy đủ khi khóa order. `TryMarkRefundPendingAsync` đổi Status nếu order Paid và payout chưa confirmed.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; row lock `FOR UPDATE` |
| HoldId | uuid | NOT NULL; UNIQUE; FK holds(Id) ON DELETE RESTRICT |
| ActorId, FeePolicyId, PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid | Actor/fee policy; FeePolicyId FK fee_policies |
| Status | varchar(32) | NOT NULL; CHECK OrderStatus; chuyển sang RefundPending nếu Paid |
| AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; CHECK nonnegative/financial snapshot |
| Currency | varchar(10) | NOT NULL DEFAULT VND |
| FeeBearer | varchar(24) | NOT NULL; snapshot hiện hành CHECK Organizer |
| FeePolicyVersion | integer | NOT NULL; CHECK >= 0 |
| FeeCalculationParametersJson, RefundFeeRulesJson | jsonb NULL | Snapshot phí; refund settlement đọc RefundFeeRulesJson |
| FeeRoundingMode | varchar(24) NULL | Rounding mode |
| OrganizerPayableMinor | bigint NULL | Payable snapshot |
| PayoutStatus | varchar(32) NULL | Enum payout; kiểm tra PayoutConfirmed |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt, ExpiresAt, PaidAt, CreatedAt, ShowStartAt, TermsAcceptedAt | timestamptz | ExpiresAt/CreatedAt NOT NULL; các mốc còn lại nullable |
| PayoutReference | varchar(200) NULL | CHECK yêu cầu reference/actor/time khi đã confirmed |
| EventName, VenueName, VenueAddress | varchar(300), varchar(200), varchar(1000) NULL | Snapshot catalog |
| BuyerFullName, BuyerEmail, BuyerPhone, TermsVersion | varchar(200), varchar(254), varchar(20), varchar(64) NULL | Snapshot buyer/consent |
| TermsAccepted | boolean NULL | CHECK buyer/consent snapshot đầy đủ hoặc tất cả NULL |
| Checks / indexes | — | chk_order_amount_nonnegative, chk_order_financial_snapshot, chk_order_payout_confirmation, chk_order_status, chk_order_buyer_consent; UNIQUE HoldId |

### Bảng side effect khác

- `outbox_messages`: ghi `payment.refund_requested` cùng transaction relational. Cột insert: id uuid PK, aggregate_type, aggregate_id, event_type, payload_json jsonb, occurred_at, published_at NULL, attempts, next_attempt_at, last_error NULL, correlation_id NULL.
- `audit_logs`: ghi refund request/outcome và check-in override. `id` uuid PK, `actor_user_id` uuid nullable FK users ON DELETE SET NULL, `action` text, `target_type`, `target_id`, `metadata_json`, `ip_address`, `user_agent` nullable, `created_at` timestamptz; index actor/time.
- Ticketing/Admission accepted-ticket lookup: contract trả các ticket ID đã check-in của order. Tên bảng/cột vật lý không được lộ qua contract này: **Cần xác nhận**.

Quan hệ: exception liên kết attempt bằng ID logic; order liên kết Hold/FeePolicy vật lý. Outbox ghi cùng transaction tạo yêu cầu; provider call và audit diễn ra sau commit.

## 5. Mapping hành động người dùng và database

### 5.1 Yêu cầu refund → POST `/api/admin/payments/{id:guid}/refunds`

- Handler: `PaymentEndpoints.Refund`.
- Access: authenticated + `PrivilegedMfa` + permission `financial.payments.refund.global`.
- Request: header `Idempotency-Key`; body `{ reason, refundReason, overrideCheckedIn?, overrideReason? }`.
- Response: 202 Accepted tại `/api/admin/payments/{attemptId}/refunds`, body `{ attemptId, status, exceptionId, requiresManualReview }`.
- Errors: 400 `invalid_idempotency_key`, `refund_reason_required`, `refund_reason_category_required`, `refund_override_reason_required`, `refund_override_reason_too_long`; 404 attempt/order không tồn tại; 409 `payout_confirmed_refund_blocked`, `payment_not_refundable`, `refund_provider_not_supported`, `order_has_checked_in_tickets` (kèm count/overrideRequired).
- Trình tự: validate header/body; đọc attempt và Booking payout protection; replay theo attempt/type/key; yêu cầu status Paid/UnknownPendingReconciliation và đúng provider; lookup ticket check-in; nếu override thì ghi audit. Relational path mở UoW, đọc DB time, lock payment attempt rồi reload, khóa Booking order rồi kiểm tra payout/status và logical refund đã có. Tạo exception Pending với `ProviderRequestId=refund-{exceptionId:N}`, set attempt RefundReason, gọi Booking đánh order RefundPending, insert exception, ghi outbox và commit.

~~~sql
-- SQL tương đương minh họa; UoW relational bao trùm các thay đổi này.
BEGIN;
SELECT "Id" FROM payment_attempts WHERE "Id" = @attemptId FOR UPDATE;
SELECT "Id" FROM orders WHERE "Id" = @orderId FOR UPDATE;
INSERT INTO payment_exceptions
  ("Id", "PaymentAttemptId", "Type", "IdempotencyKey", "ProviderRequestId",
   "Reason", "RefundReason", "AmountMinor", "ProviderReference", "Status", "CreatedAt")
VALUES (@exceptionId, @attemptId, 'RefundPendingProviderConfirmation', @key,
        @stableProviderRequestId, @reason, @refundReason, @amountMinor,
        @providerReference, 'Pending', @databaseNow);
UPDATE payment_attempts SET "RefundReason" = @refundReason WHERE "Id" = @attemptId;
UPDATE orders SET "Status" = 'RefundPending'
WHERE "Id" = @orderId AND "Status" = 'Paid' AND "PayoutStatus" <> 'PayoutConfirmed';
INSERT INTO outbox_messages (..., event_type, ...)
VALUES (..., 'payment.refund_requested', ...);
COMMIT;
~~~

- Sau commit: ghi audit requested; thiếu `ProviderTransactionReference` thì set exception RequiresManualReview/note và trả Accepted. Nếu có capture ref, gọi `CreateRefundAsync` ngoài transaction với toàn bộ amount/currency và stable ProviderRequestId. Timeout/network/parse uncertainty đặt attempt UnknownPendingReconciliation, lên lịch reconcile và không đánh Refunded. Provider Succeeded thiếu tiền/currency đưa manual review; nếu có thì `ApplyVerifiedRefundAsync` mở transaction mới, khóa attempt rồi exception, kiểm tra reference/amount/currency/order/payout, đặt attempt Refunded và exception Pending thành Refunded, cập nhật refund fee snapshot fields nếu áp dụng, ghi `payment.refunded` outbox rồi commit. Provider Pending lưu refund reference và lịch reconcile; không gửi refund lại khi chỉ cần query.

- Transaction/lock/rollback: tạo yêu cầu và outbox cùng transaction trên relational DB; DbUpdateException rollback rồi đọc unique winner để trả replay. Provider call không giữ transaction. Settlement refund có transaction/locks riêng và rollback nếu reference, amount, payout hoặc business rule không đạt. Với provider không relational, fallback ghi outbox qua repository không có cross-module UoW; ứng dụng hiện hành dùng relational PostgreSQL.
