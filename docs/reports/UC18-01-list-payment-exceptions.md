# UC18-01 — Tra cứu ngoại lệ thanh toán

## 1. Tóm tắt chức năng

Admin có quyền tài chính tra cứu hàng đợi ngoại lệ thanh toán theo loại, trạng thái và dấu hiệu cần review thủ công. API join `payment_exceptions` với `payment_attempts`, đếm tổng và phân trang theo thời gian tạo giảm dần rồi ID giảm dần. Đây là truy vấn `AsNoTracking`, chỉ đọc và không mở transaction ghi hay row lock. Kết quả trả các thông tin tiền, provider, trạng thái reconcile và acknowledgement để phục vụ xử lý tiếp.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC18-01 |
| Name | Tra cứu ngoại lệ thanh toán |
| Description | Tìm và phân trang các payment exception cùng thông tin attempt liên quan. |
| Actors | Admin tài chính đã xác thực, MFA step-up và có quyền `financial.payments.review.global`. |
| Priority | Must have |
| Trigger | GET `/api/admin/payment-exceptions` |
| Preconditions | Caller đáp ứng authorization, MFA và permission của route. |
| Postconditions | Trả danh sách `items`, `total`, `page`, `pageSize`; không thay đổi dữ liệu. |
| Basic flow | Chuẩn hóa page/pageSize → join exception và attempt → áp filter hợp lệ → đếm kết quả → sắp xếp, phân trang và chiếu response. |
| Alternative flow | Có thể lọc `type`, `status`, `requiresManualReview`, `excludeAcknowledged`; page mặc định tối thiểu là 1, pageSize mặc định 20 và giới hạn 1–100. |
| Exception flow | `status` không parse được thành Pending/Resolved/Refunded trả 400 `invalid_status`; quyền không đạt bị authorization middleware từ chối. |
| Business rules | `requiresManualReview=true` khớp khi exception hoặc attempt cần review, hoặc exception có type `PaymentRequiresManualReview`. `excludeAcknowledged=true` chỉ giữ exception chưa có `ManualReviewAcknowledgedAt`. |
| Non-functional requirements | `AsNoTracking`; thứ tự ổn định theo `CreatedAt DESC, Id DESC`; truy vấn có cancellation token. |

## 3. Sequence diagram

![UC18-01 — Tra cứu ngoại lệ thanh toán](../diagrams/sequence/by-usecase/seq-UC18-01.png)

File chỉnh sửa: [seq-UC18-01.drawio](../diagrams/sequence/by-usecase/seq-UC18-01.drawio).

## 4. Bảng dữ liệu liên quan

### payment_exceptions — ngoại lệ được tìm và hiển thị

API không materialize entity đầy đủ; LINQ chỉ chiếu các cột dưới đây và dùng thêm cột lọc/sắp xếp.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; sort tie-breaker và response exceptionId |
| PaymentAttemptId | uuid | NOT NULL; khóa liên kết logic sang payment_attempts, không có FK được cấu hình |
| Type | varchar(80) | NOT NULL; filter và response |
| Status | varchar(40) | NOT NULL; CHECK Pending/Resolved/Refunded; concurrency token |
| Reason | varchar(1000) NULL | Response |
| AmountMinor | bigint | NOT NULL; CHECK >= 0; response |
| ActualAmountMinor | bigint NULL | CHECK >= 0 nếu có; response |
| ActualCurrency | varchar(10) NULL | Response |
| Provider | varchar(32) NULL | Response fallback sang attempt.Provider |
| CreatedBy | varchar(100) NULL | Response |
| ProviderEventKey | varchar(255) NULL | Response |
| ProviderReference | varchar(100) | NOT NULL; response |
| ProviderRefundReference | varchar(100) NULL | Response |
| IdempotencyKey | varchar(255) NULL | Response |
| RequiresManualReview | boolean | NOT NULL; filter/response |
| ReconciliationAttempts | integer | NOT NULL; response |
| ReconciliationNote | varchar(500) NULL | Response |
| ManualReviewAcknowledgedAt | timestamptz NULL | Filter/response |
| ManualReviewAcknowledgedBy | varchar(100) NULL | Response |
| CreatedAt | timestamptz | NOT NULL; sort/response |
| Indexes | — | UNIQUE (PaymentAttemptId, Type); UNIQUE (PaymentAttemptId, Type, IdempotencyKey); index (Type, Status, CreatedAt) |

### payment_attempts — attempt được join để lấy order/provider/payment status

Truy vấn chỉ chiếu các cột dưới đây; không materialize entity đầy đủ.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; join với PaymentAttemptId |
| OrderId | uuid | NOT NULL; response |
| Provider | varchar(32) | NOT NULL; response fallback và dùng cột lọc nghiệp vụ |
| Currency | varchar(10) | NOT NULL; CHECK thuộc danh sách currency hiện hành; response |
| Status | varchar(40) | NOT NULL; CHECK enum payment status; concurrency token; response |
| RequiresManualReview | boolean | NOT NULL; filter/response |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); unique partial OrderId cho Pending/UnknownPendingReconciliation và unique partial OrderId cho Paid |

Quan hệ: hai bảng được join bằng `payment_exceptions.PaymentAttemptId = payment_attempts.Id`; đây là liên kết logic, không có FK được cấu hình cho PaymentAttemptId.

## 5. Mapping hành động người dùng và database

### 5.1 Tra cứu ngoại lệ → GET `/api/admin/payment-exceptions`

- Handler: `PaymentEndpoints.ListExceptions`.
- Access: authenticated + `PrivilegedMfa` + permission `financial.payments.review.global`.
- Request: query `page`, `pageSize`, `type`, `status`, `requiresManualReview`, `excludeAcknowledged`.
- Response: 200 `{ items, total, page, pageSize }`; mỗi item gồm exception/attempt ID, order, loại/trạng thái, số tiền, provider/reference, cờ review, reconciliation và acknowledgement.
- Errors: 400 `{ error: "invalid_status" }` khi `status` không phải enum hợp lệ.
- Trình tự: chuẩn hóa page và pageSize; đếm join `payment_exceptions`/`payment_attempts`; áp các filter; lấy trang với `CreatedAt DESC, Id DESC`. Không ghi database.

~~~sql
-- SQL tương đương minh họa cho LINQ; chỉ SELECT.
SELECT e."Id", e."PaymentAttemptId", a."OrderId", e."Type", e."Status",
       e."Reason", e."AmountMinor", e."ActualAmountMinor", e."ActualCurrency",
       COALESCE(e."Provider", a."Provider") AS "Provider", a."Currency",
       e."ProviderReference", e."ProviderRefundReference", e."IdempotencyKey",
       e."RequiresManualReview", a."RequiresManualReview" AS "AttemptRequiresManualReview",
       a."Status" AS "PaymentStatus", e."ReconciliationAttempts", e."ReconciliationNote",
       e."ManualReviewAcknowledgedAt", e."ManualReviewAcknowledgedBy", e."CreatedAt"
FROM payment_exceptions e
JOIN payment_attempts a ON a."Id" = e."PaymentAttemptId"
WHERE (@type IS NULL OR e."Type" = @type)
  AND (@status IS NULL OR e."Status" = @status)
  AND (@excludeAcknowledged = FALSE OR e."ManualReviewAcknowledgedAt" IS NULL)
ORDER BY e."CreatedAt" DESC, e."Id" DESC
OFFSET @skip LIMIT @pageSize;
~~~

- Transaction/lock/rollback: không có DML, transaction ghi hoặc row lock; không có gì để rollback.
