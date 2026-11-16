# UC12-04 — Yêu cầu capture giao dịch PayPal

## 1. Tóm tắt chức năng

Buyer đã đăng nhập yêu cầu capture PayPal order token thuộc payment attempt của chính mình. Backend tìm attempt theo ActorId, provider và ProviderReference rồi gọi provider capture. API không đánh dấu Paid từ kết quả capture đơn lẻ; webhook hoặc provider query đã xác minh mới được chuyển trạng thái tài chính. Nếu timeout khiến kết quả capture không rõ, attempt được chuyển sang UnknownPendingReconciliation để worker tiếp tục đối soát.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-04 |
| Name | Yêu cầu capture giao dịch PayPal |
| Description | Gửi yêu cầu capture cho attempt PayPal thuộc buyer hiện tại. |
| Actors | Người mua vé đã đăng nhập, PayPal. |
| Priority | Must have |
| Trigger | POST /api/payments/paypal/capture |
| Preconditions | Authenticated; request có OrderToken; attempt PayPal thuộc actor tồn tại. |
| Postconditions | Capture được provider xử lý; Paid không được ghi từ endpoint này. Timeout đánh dấu UnknownPendingReconciliation nếu attempt vẫn Pending. |
| Basic flow | Kiểm tra provider/actor/token → đọc attempt theo owner → nếu đã Paid thì trả already_paid → gọi PayPal capture → trả provider status và transaction reference. |
| Alternative flow | Attempt đã Paid trả 200 already_paid; provider trả Pending/Failed/Unknown thì API trả status tương ứng. |
| Exception flow | 400 order_token_required; 404 không tìm thấy attempt owner-scoped; 503 provider không phải PayPal; timeout trả 202 UnknownPendingReconciliation. |
| Business rules | Chỉ webhook/provider query đã xác minh mới ghi Paid; endpoint không tự settle capture response. |
| Non-functional requirements | Owner scope trong truy vấn; optimistic concurrency ngăn ghi đè transition webhook; timeout persistence có giới hạn 5 giây. |

## 3. Sequence diagram

![UC12-04 — Yêu cầu capture giao dịch PayPal](../diagrams/sequence/by-usecase/seq-UC12-04.png)

File chỉnh sửa: [seq-UC12-04.drawio](../diagrams/sequence/by-usecase/seq-UC12-04.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — entity owner-scoped

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| OrderId, ActorId | uuid | NOT NULL; ID liên module, không FK |
| IdempotencyKey | varchar(255) | NOT NULL |
| Provider | varchar(32) | NOT NULL |
| ProviderReference | varchar(100) | NOT NULL; UNIQUE |
| ProviderRequestId | varchar(255) NULL | Checkout request ID |
| ProviderTransactionReference | varchar(100) NULL | Mã transaction |
| ProviderApprovalUrl | varchar(2048) NULL | Approval URL |
| AmountMinor | bigint | NOT NULL; CHECK > 0 |
| Currency | varchar(10) | NOT NULL; CHECK supported currency |
| Status | varchar(40) | NOT NULL; CHECK enum; concurrency token |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, RefundedAt, NextReconciliationAt, LastReconciledAt | timestamptz NULL | State/reconciliation timestamps |
| RefundReason | varchar(32) NULL | Enum string |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Note an toàn |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); UNIQUE partial order cho Pending/UnknownPendingReconciliation và Paid |

API materialize toàn bộ PaymentAttempt bằng SingleOrDefaultAsync. OrderId/ActorId không có FK vật lý trong Payment schema.

## 5. Mapping hành động người dùng và database

### 5.1 Capture PayPal → POST /api/payments/paypal/capture

- Handler: PaymentEndpoints.CapturePayPalPayment.
- Access: RequireAuthorization; tìm attempt với ActorId hiện tại.
- Request: body { orderToken }.
- Response: 200 { status, transactionReference }; nếu Paid trước đó trả { status: "already_paid" }; timeout trả 202 { status: "UnknownPendingReconciliation" }.
- Errors: 400 order_token_required; 404 attempt không tồn tại hoặc không thuộc actor; 503 provider binding không phải PayPal.
- Trình tự: SELECT toàn PaymentAttempt theo ActorId + Provider='PayPal' + ProviderReference=OrderToken; nếu chưa Paid gọi IPaymentProvider.CapturePaymentAsync. Nếu thành công/không thành công có phản hồi, chỉ trả capture.Status và TransactionReference. Khi HTTP/timeout/cancellation không rõ kết quả, reload row; nếu vẫn Pending thì UPDATE Status=UnknownPendingReconciliation, ReconciliationNote và NextReconciliationAt.

~~~sql
SELECT *
FROM payment_attempts
WHERE "ActorId"=@actorId AND "Provider"='PayPal' AND "ProviderReference"=@orderToken;

-- Chỉ nhánh timeout; status được kiểm tra lại sau reload.
UPDATE payment_attempts
SET "Status"='UnknownPendingReconciliation',
    "ReconciliationNote"='capture_outcome_unknown',
    "NextReconciliationAt"=now()
WHERE "Id"=@attemptId AND "Status"='Pending';
~~~

- Transaction/lock/rollback: Không mở cross-module transaction; SaveChanges của nhánh timeout dùng concurrency token Status/ReconciliationAttempts. DbUpdateConcurrencyException bị bỏ qua vì webhook đã thắng race. Capture provider không thể rollback; state Paid để webhook/query xác minh.
