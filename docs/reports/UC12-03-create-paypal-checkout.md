# UC12-03 — Tạo checkout PayPal

## 1. Tóm tắt chức năng

Người mua đã đăng nhập tạo hoặc tiếp tục PayPal checkout cho order đang chờ thanh toán. Backend kiểm tra quyền sở hữu order, deadline, currency và attempt đang mở, sau đó lưu attempt cùng provider request ID ổn định trước khi gọi PayPal. Khi provider trả remote reference và approval URL, backend lưu chúng vào attempt và trả URL cho buyer. Request provider nằm ngoài transaction database; retry dùng lại cùng attempt và request ID để tránh tạo checkout trùng.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-03 |
| Name | Tạo checkout PayPal |
| Description | Tạo PayPal checkout idempotent và lưu approval URL để buyer tiếp tục thanh toán. |
| Actors | Người mua vé đã đăng nhập, PayPal. |
| Priority | Must have |
| Trigger | POST /api/payments/paypal/attempts |
| Preconditions | Authenticated; Idempotency-Key 1–255 ký tự; order thuộc actor, PendingPayment, còn hạn ít nhất 3 phút; provider hỗ trợ currency. |
| Postconditions | Attempt Pending có ProviderRequestId; khi PayPal trả thành công, ProviderReference và ProviderApprovalUrl được lưu. |
| Basic flow | Validate request → tìm replay → đọc order snapshot → kiểm tra attempt đang mở → lưu attempt và fee record → gọi PayPal với request ID bền vững → lưu provider reference/approval URL → trả response. |
| Alternative flow | Cùng key hoặc cùng buyer có attempt PayPal Pending tiếp tục checkout hiện có; response đã lưu trả URL mà không gọi PayPal lại. |
| Exception flow | 400 key/orderId; 401 chưa đăng nhập; 404 order không thuộc actor; 409 order không payable, hold sắp hết hạn, attempt provider khác đang mở hoặc đang reconcile; 422 currency không hỗ trợ; 502 kết quả gọi provider không xác định. |
| Business rules | PayPal chỉ được gọi sau khi attempt đã được lưu; PayPal Request ID giữ ổn định; approval URL chỉ trả cho owner; chỉ webhook/query đã xác minh mới chuyển payment sang Paid. |
| Non-functional requirements | Unique idempotency/index theo order; xử lý concurrent insert bằng đọc lại winner; không log approval URL hoặc provider secrets. |

## 3. Sequence diagram

![UC12-03 — Tạo checkout PayPal](../diagrams/sequence/by-usecase/seq-UC12-03.png)

File chỉnh sửa: [seq-UC12-03.drawio](../diagrams/sequence/by-usecase/seq-UC12-03.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — attempt PayPal

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| OrderId, ActorId | uuid | NOT NULL; ID Booking order và Identity user, không FK liên module |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL; PayPal |
| ProviderReference | varchar(100) | NOT NULL; khởi tạo local rồi thay bằng remote order reference; UNIQUE |
| ProviderRequestId | varchar(255) NULL | Checkout request id ổn định, tạo từ attempt ID |
| ProviderTransactionReference | varchar(100) NULL | Capture reference |
| ProviderApprovalUrl | varchar(2048) NULL | Link PayPal; chỉ owner đọc lại |
| AmountMinor | bigint | NOT NULL; CHECK > 0 |
| Currency | varchar(10) | NOT NULL; CHECK thuộc currency hỗ trợ |
| Status | varchar(40) | NOT NULL; CHECK enum PaymentStatus; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt, NextReconciliationAt, LastReconciledAt | timestamptz NULL | Thời gian state/reconcile |
| RefundReason | varchar(32) NULL | PaymentRefundReason lưu dạng string |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Note an toàn |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); UNIQUE partial OrderId cho Pending/UnknownPendingReconciliation và riêng Paid |

### provider_fee_records — phí provider chưa đối soát

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| PaymentAttemptId | uuid | NOT NULL; FK payment_attempts(Id) ON DELETE CASCADE; UNIQUE |
| AmountMinor | bigint NULL | NULL khi chưa biết |
| Currency | varchar(10) | NOT NULL |
| Status | varchar(16) | NOT NULL; khởi tạo Unknown |
| Source, ReferenceId, ReportedAt | varchar(100), varchar(200), timestamptz NULL | Bắt buộc khi phí đã Reported/Reconciled |
| Check / index | — | Trạng thái Unknown yêu cầu AmountMinor NULL; trạng thái đã báo yêu cầu amount không âm và đủ metadata; index (Status, ReportedAt) |

### orders — dữ liệu Booking qua payment-state contract

Contract đọc order theo Id + ActorId, trả Status, ExpiresAt, BuyerTotalMinor, Currency. EF hiện materialize Order đầy đủ.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL; UNIQUE; FK holds(Id) RESTRICT |
| ActorId, FeePolicyId, PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid | FeePolicyId FK fee_policies; actor ID không FK được cấu hình |
| Status | varchar(32) | NOT NULL; CHECK các trạng thái order |
| AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; CHECK snapshot tài chính |
| Currency | varchar(10) | NOT NULL DEFAULT VND |
| FeeBearer, FeeRoundingMode | varchar(24) | FeeBearer NOT NULL; rounding nullable |
| FeePolicyVersion | integer | NOT NULL; CHECK >= 0 |
| FeeCalculationParametersJson, RefundFeeRulesJson | jsonb NULL | Snapshot fee |
| OrganizerPayableMinor | bigint NULL | Snapshot payout |
| PayoutStatus | varchar(32) NULL | Enum string |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt, PaidAt, TermsAcceptedAt | timestamptz NULL | Mốc nghiệp vụ |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PayoutReference | varchar(200) NULL | CHECK bắt buộc khi PayoutConfirmed |
| EventName, VenueName, VenueAddress | varchar(300), varchar(200), varchar(1000) NULL | Catalog snapshots |
| BuyerFullName, BuyerEmail, BuyerPhone, TermsVersion | varchar(200), varchar(254), varchar(20), varchar(64) NULL | Buyer/consent snapshots |
| ShowStartAt | timestamptz NULL | Show snapshot |
| TermsAccepted | boolean NULL | CHECK yêu cầu đủ snapshot hoặc tất cả NULL |
| Checks / index | — | Các check amount, financial snapshot, payout, status, buyer consent; UNIQUE HoldId |

## 5. Mapping hành động người dùng và database

### 5.1 Tạo PayPal checkout → POST /api/payments/paypal/attempts

- Handler: PaymentEndpoints.CreatePayPalAttempt; gọi EnsurePayPalCheckoutAsync.
- Access: RequireAuthorization; actor từ ICurrentUserContext.
- Request: Header Idempotency-Key; body { orderId }.
- Response: 201 khi tạo mới, 200 khi replay; body { attemptId, provider, providerReference, status, redirectUrl }.
- Errors: 400 invalid_idempotency_key/order_id_required; 401 thiếu actor; 404 order không tồn tại/không thuộc actor; 409 order_not_payable, hold_expiring, payment_amount_not_positive, payment_attempt_active, payment_pending_reconciliation hoặc idempotency key thuộc provider khác; 422 currency_not_supported; 502 provider checkout có outcome chưa rõ; 503 provider chưa được cấu hình PayPal.
- Trình tự: đọc NOW() database; tìm attempt theo ActorId + OrderId + IdempotencyKey; gọi Booking contract để đọc order; kiểm tra attempt Unknown và Pending; INSERT payment_attempts với Provider=PayPal, ProviderRequestId ổn định và fee record Unknown. Tiếp theo gọi PayPal ngoài transaction bằng ProviderRequestId làm idempotency key; sau response, reload attempt rồi UPDATE ProviderReference, ProviderApprovalUrl, ReconciliationNote.

~~~sql
-- SQL tương đương minh họa; provider call là HTTP, không nằm trong SQL transaction.
SELECT *
FROM payment_attempts
WHERE "ActorId" = @actorId AND "OrderId" = @orderId AND "IdempotencyKey" = @key;

SELECT *
FROM payment_attempts
WHERE "OrderId" = @orderId AND "Status" = 'Pending';

INSERT INTO payment_attempts
    ("Id","OrderId","ActorId","IdempotencyKey","Provider","ProviderReference",
     "ProviderRequestId","AmountMinor","Currency","Status","ExpiresAt","CreatedAt")
VALUES (@id,@orderId,@actorId,@key,'PayPal',@localReference,@requestId,
        @buyerTotalMinor,@currency,'Pending',@expiresAt,@dbNow);

-- Sau PayPal CreateCheckoutAsync trả remote reference và approval URL:
UPDATE payment_attempts
SET "ProviderReference"=@providerReference,
    "ProviderApprovalUrl"=@approvalUrl,
    "ReconciliationNote"=NULL
WHERE "Id"=@attemptId AND "Status"='Pending';
~~~

- Transaction/lock/rollback: Hai insert Payment/fee do EF SaveChanges; PayPal HTTP call diễn ra sau commit. Unique index xử lý race, code đọc lại attempt thắng. Nếu provider call timeout/exception, attempt và ProviderRequestId được giữ lại; endpoint ghi note nếu row vẫn Pending rồi trả 502 để request sau tiếp tục cùng checkout. Không có rollback provider-side.
