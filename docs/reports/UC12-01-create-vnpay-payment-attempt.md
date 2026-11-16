# UC12-01 — Tạo yêu cầu thanh toán VNPAY

## 1. Tóm tắt chức năng

Người mua đã đăng nhập tạo payment attempt cho một order còn hạn thanh toán. Backend lấy số tiền và currency từ Booking, kiểm tra provider, thời hạn và idempotency rồi ghi attempt cùng bản ghi phí provider chưa biết. Sau khi ghi, backend tạo URL VNPAY từ attempt; route chỉ được map khi VNPAY được bật. Tạo attempt không xác nhận order đã thanh toán và không mở transaction chung với Booking.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-01 |
| Name | Tạo yêu cầu thanh toán VNPAY |
| Description | Tạo payment attempt idempotent và trả URL chuyển sang VNPAY. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/payments/attempts |
| Preconditions | VNPAY bật; người dùng có user ID; order thuộc người dùng, PendingPayment, chưa hết hạn; Idempotency-Key dài 1–255 ký tự. |
| Postconditions | Tạo attempt Pending và provider fee record Unknown; response chứa redirectUrl. |
| Basic flow | Kiểm tra actor/key/body → tìm replay → đọc snapshot order và giờ DB → kiểm tra deadline, số tiền, currency, attempt khác → insert attempt và fee record → kiểm tra lại order → trả URL VNPAY. |
| Alternative flow | Cùng actor/order/key và provider trả attempt cũ; đua insert có thể đọc lại attempt thắng và trả URL tương ứng. |
| Exception flow | 400 key/orderId không hợp lệ; 401 thiếu actor; 404 order không tồn tại hoặc không thuộc actor; 409 order không thể thanh toán, hold sắp hết hạn, attempt đang hoạt động hoặc đang reconcile; 422 currency không được VNPAY hỗ trợ. |
| Business rules | Order còn ít nhất 3 phút; số tiền dương; VNPAY chỉ hỗ trợ VND; một Idempotency-Key không được dùng chéo provider; attempt UnknownPendingReconciliation chặn tạo attempt mới. |
| Non-functional requirements | Unique index bảo vệ idempotency và trạng thái attempt theo order; giờ kiểm tra lấy từ database; URL được dựng server-side. |

## 3. Sequence diagram

![UC12-01 — Tạo yêu cầu thanh toán VNPAY](../diagrams/sequence/by-usecase/seq-UC12-01.png)

File chỉnh sửa: [seq-UC12-01.drawio](../diagrams/sequence/by-usecase/seq-UC12-01.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — attempt và trạng thái tài chính

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| OrderId, ActorId | uuid | NOT NULL; ID Booking order và Identity user, không có FK liên module |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL; VNPay |
| ProviderReference | varchar(100) | NOT NULL; UNIQUE |
| ProviderRequestId | varchar(255) NULL | Key request bền vững cho provider |
| ProviderTransactionReference | varchar(100) NULL | Mã capture/provider transaction |
| ProviderApprovalUrl | varchar(2048) NULL | Không có với VNPAY; PayPal URL chỉ trả cho owner |
| AmountMinor | bigint | NOT NULL; CHECK > 0 |
| Currency | varchar(10) | NOT NULL; CHECK thuộc CurrencyCatalog hiện hành |
| Status | varchar(40) | NOT NULL; CHECK Pending/Paid/Expired/Refunded/UnknownPendingReconciliation; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt, NextReconciliationAt, LastReconciledAt | timestamptz NULL | Thời điểm chuyển trạng thái và lịch reconcile |
| RefundReason | varchar(32) NULL | PaymentRefundReason lưu dạng string |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Ghi chú an toàn cho vận hành |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); UNIQUE partial OrderId khi Status Pending/UnknownPendingReconciliation; UNIQUE partial OrderId khi Status Paid |

### provider_fee_records — khởi tạo trạng thái phí provider

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| PaymentAttemptId | uuid | NOT NULL; FK payment_attempts(Id) ON DELETE CASCADE; UNIQUE |
| AmountMinor | bigint NULL | Phí provider; NULL khi Status=Unknown |
| Currency | varchar(10) | NOT NULL |
| Status | varchar(16) | NOT NULL; Unknown/Reported/Reconciled |
| Source | varchar(100) NULL | Nguồn báo phí |
| ReferenceId | varchar(200) NULL | Mã đối soát phí |
| ReportedAt | timestamptz NULL | Thời điểm ghi nhận |
| Check / indexes | — | Unknown yêu cầu AmountMinor NULL; Reported/Reconciled yêu cầu amount không âm và Source/ReferenceId/ReportedAt có giá trị; index (Status, ReportedAt) |

### orders — snapshot lấy qua Booking payment-state contract

EF materialize Order trước khi contract trả snapshot gồm Status, ExpiresAt, BuyerTotalMinor và Currency. Các trường Order khác vẫn được đọc bởi truy vấn materialize đầy đủ.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL; UNIQUE; FK holds(Id) ON DELETE RESTRICT |
| ActorId, FeePolicyId, PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid | Actor/fee policy và các actor payout; FeePolicyId FK fee_policies(Id), các actor ID không có FK được cấu hình |
| Status | varchar(32) | NOT NULL; CHECK thuộc PendingPayment/Paid/Expired/LateSuccessRefundPending/Refunded/RefundPending |
| AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; CHECK snapshot tài chính không âm và quan hệ tổng tiền |
| Currency | varchar(10) | NOT NULL, DEFAULT VND |
| FeeBearer | varchar(24) | NOT NULL theo entity; snapshot hiện hành CHECK Organizer |
| FeePolicyVersion | integer | NOT NULL; CHECK >= 0 |
| FeeCalculationParametersJson, RefundFeeRulesJson | jsonb NULL | Snapshot tính phí và quy tắc refund |
| FeeRoundingMode | varchar(24) NULL | Chế độ làm tròn |
| OrganizerPayableMinor | bigint NULL | Khoản phải trả organizer |
| PayoutStatus | varchar(32) NULL | Enum lưu dạng string |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt, ExpiresAt, PaidAt, CreatedAt, ShowStartAt, TermsAcceptedAt | timestamptz | Các mốc thời gian; ExpiresAt/CreatedAt NOT NULL, các trường còn lại nullable |
| PayoutReference | varchar(200) NULL | CHECK yêu cầu reference, actor và thời điểm khi PayoutConfirmed |
| EventName, VenueName, VenueAddress | varchar(300), varchar(200), varchar(1000) NULL | Snapshot catalog |
| BuyerFullName, BuyerEmail, BuyerPhone, TermsVersion | varchar(200), varchar(254), varchar(20), varchar(64) NULL | Snapshot PII/đồng ý điều khoản |
| TermsAccepted | boolean NULL | Lịch sử cũ có thể NULL; CHECK yêu cầu đủ buyer/consent hoặc tất cả NULL |
| Checks / index | — | chk_order_amount_nonnegative; chk_order_financial_snapshot; chk_order_payout_confirmation; chk_order_status; chk_order_buyer_consent; UNIQUE HoldId |

Quan hệ vật lý: payment_attempts không khai báo FK tới orders hoặc users; provider_fee_records có FK tới payment_attempts. Order liên kết vật lý với Hold và FeePolicy.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo VNPAY attempt → POST /api/payments/attempts

- Handler: PaymentEndpoints.CreateAttempt.
- Access: RequireAuthorization; actor lấy từ ICurrentUserContext. Route chỉ được đăng ký khi Payment:Vnpay:Enabled=true.
- Request: Header Idempotency-Key; body { orderId }.
- Response: 201 { attemptId, redirectUrl }; replay thành công trả 200 với cùng attempt/URL.
- Errors: 400 invalid_idempotency_key hoặc order_id_required; 401 thiếu user ID; 404 order không tồn tại hoặc không thuộc actor; 409 order_not_payable, hold_expiring, payment_amount_not_positive, payment_attempt_active hoặc payment_pending_reconciliation; 422 currency_not_supported; key đã thuộc provider khác trả conflict.
- Trình tự: SELECT payment_attempts theo ActorId + OrderId + IdempotencyKey; nếu chưa có thì Booking contract đọc orders theo Id + ActorId. Đọc NOW() từ database; kiểm tra order còn PendingPayment, còn hạn ít nhất 3 phút, tiền dương, currency VND; SELECT attempt Unknown hoặc Pending còn hạn theo OrderId; INSERT payment_attempts và provider_fee_records; sau khi SaveChanges, contract kiểm tra lại order; tạo URL từ ProviderReference, AmountMinor, Currency và ExpiresAt.

~~~sql
-- SQL tương đương minh họa; EF SaveChanges ghi attempt và fee record.
SELECT *
FROM payment_attempts
WHERE "ActorId" = @actorId AND "OrderId" = @orderId AND "IdempotencyKey" = @key;

SELECT NOW();

SELECT *
FROM payment_attempts
WHERE "OrderId" = @orderId
  AND (("Status" = 'Pending' AND "ExpiresAt" > @now)
       OR "Status" = 'UnknownPendingReconciliation');

INSERT INTO payment_attempts
    ("Id","OrderId","ActorId","IdempotencyKey","Provider","ProviderReference",
     "AmountMinor","Currency","Status","ExpiresAt","CreatedAt")
VALUES (@id,@orderId,@actorId,@key,'VNPay',@providerReference,
        @buyerTotalMinor,@currency,'Pending',@expiresAt,@now);

INSERT INTO provider_fee_records
    ("Id","PaymentAttemptId","Currency","Status")
VALUES (@feeId,@attemptId,@currency,'Unknown');
~~~

- Transaction/lock/rollback: Endpoint không mở cross-module transaction hoặc row lock; EF SaveChanges có transaction cho hai insert trên relational provider. Unique indexes chọn winner khi request đua; handler đọc lại theo idempotency key hoặc trả conflict nếu attempt khác đang chiếm order. Nếu lần kiểm tra order sau insert thất bại, endpoint trả 409 nhưng không xóa attempt vừa ghi.
