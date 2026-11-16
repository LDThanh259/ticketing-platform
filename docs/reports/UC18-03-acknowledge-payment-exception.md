# UC18-03 — Ghi nhận / bỏ ghi nhận đã xem ngoại lệ

## 1. Tóm tắt chức năng

Admin tài chính đánh dấu một exception đang Pending và cần review thủ công là đã xem hoặc bỏ dấu đã xem. Backend tải đầy đủ `payment_exceptions`, cập nhật thời điểm và user thực hiện rồi ghi audit tương ứng. Nếu trạng thái đã trùng yêu cầu, API trả dữ liệu hiện tại mà không ghi database. Cập nhật exception và audit là hai thao tác riêng, không nằm trong cùng transaction.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC18-03 |
| Name | Ghi nhận / bỏ ghi nhận đã xem ngoại lệ |
| Description | Lưu trạng thái acknowledgement của một ngoại lệ đang chờ manual review. |
| Actors | Admin tài chính đã xác thực, MFA step-up và có quyền `financial.payments.review.global`. |
| Priority | Should have |
| Trigger | POST `/api/admin/payment-exceptions/{id:guid}/acknowledgement` |
| Preconditions | Exception tồn tại, Status Pending và exception.RequiresManualReview hoặc Type là `PaymentRequiresManualReview`. |
| Postconditions | Khi thay đổi: lưu acknowledgedAt/by hoặc xóa cả hai; ghi audit action tương ứng. |
| Basic flow | Đọc exception → kiểm tra manual review → nếu trạng thái khác yêu cầu thì cập nhật timestamp/user → SaveChanges → ghi audit → trả trạng thái. |
| Alternative flow | Nếu trạng thái đã bằng request.Acknowledged, trả 200 với trạng thái hiện tại, không ghi hoặc audit. |
| Exception flow | 404 không tồn tại; 409 `payment_exception_not_in_manual_review` nếu không còn Pending hoặc không thuộc hàng review. |
| Business rules | Acknowledge đặt timestamp UTC và UserId dạng chuỗi; unacknowledge đặt cả timestamp và user về NULL. |
| Non-functional requirements | Route yêu cầu privileged MFA; database và audit có thể lệch nếu một thao tác thành công còn thao tác kia thất bại do không có transaction chung. |

## 3. Sequence diagram

![UC18-03 — Ghi nhận / bỏ ghi nhận đã xem ngoại lệ](../diagrams/sequence/by-usecase/seq-UC18-03.png)

File chỉnh sửa: [seq-UC18-03.drawio](../diagrams/sequence/by-usecase/seq-UC18-03.drawio).

## 4. Bảng dữ liệu liên quan

### payment_exceptions — trạng thái manual review

EF tải entity đầy đủ; cột ghi là `ManualReviewAcknowledgedAt` và `ManualReviewAcknowledgedBy`.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; lookup theo route id |
| PaymentAttemptId | uuid | NOT NULL; ID liên module, không có FK |
| Type | varchar(80) | NOT NULL; kiểm tra manual review |
| IdempotencyKey, ProviderRequestId | varchar(255) NULL | Key xử lý liên quan |
| Reason | varchar(1000) NULL | Lý do |
| RefundReason | varchar(32) NULL | Enum refund |
| AmountMinor | bigint | NOT NULL; CHECK >= 0 |
| ActualAmountMinor | bigint NULL | CHECK >= 0 nếu có |
| ActualCurrency | varchar(10) NULL | Số tiền thực tế provider báo |
| Provider | varchar(32) NULL | Provider |
| ProviderReference | varchar(100) | NOT NULL |
| ProviderEventKey | varchar(255) NULL | Event key |
| CreatedBy | varchar(100) NULL | Người tạo |
| ProviderRefundReference | varchar(100) NULL | Refund reference |
| Status | varchar(40) | NOT NULL; CHECK Pending/Resolved/Refunded; concurrency token |
| CreatedAt | timestamptz | NOT NULL |
| ReconciliationAttempts | integer | NOT NULL; concurrency token |
| NextReconciliationAt, LastReconciledAt | timestamptz NULL | Lịch sử reconcile |
| RequiresManualReview | boolean | NOT NULL |
| ReconciliationNote | varchar(500) NULL | Ghi chú |
| ManualReviewAcknowledgedAt | timestamptz NULL | Cột cập nhật; không có default được cấu hình |
| ManualReviewAcknowledgedBy | varchar(100) NULL | Cột cập nhật, lưu UserId dạng chuỗi |
| Indexes | — | UNIQUE (PaymentAttemptId, Type); UNIQUE (PaymentAttemptId, Type, IdempotencyKey); index (Type, Status, CreatedAt) |

### audit_logs — lịch sử thao tác admin

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| actor_user_id | uuid NULL | FK users; ON DELETE SET NULL |
| action | text | NOT NULL; `payment.manual_review.acknowledged` hoặc `.unacknowledged` |
| target_type, target_id | text NULL | Đối tượng `payment_exception` và ID |
| metadata_json | jsonb/text NULL | Chứa paymentAttemptId |
| ip_address, user_agent | text NULL | Context request |
| created_at | timestamptz | NOT NULL |
| Indexes | — | Index actor_user_id và created_at |

Quan hệ: audit actor có FK tới Identity user; `PaymentAttemptId` của exception là liên kết logic, không FK.

## 5. Mapping hành động người dùng và database

### 5.1 Cập nhật acknowledgement → POST `/api/admin/payment-exceptions/{id:guid}/acknowledgement`

- Handler: `PaymentEndpoints.SetManualReviewAcknowledgement`.
- Access: authenticated + `PrivilegedMfa` + `financial.payments.review.global`.
- Request: `{ "acknowledged": true|false }`.
- Response: 200 `{ acknowledged, acknowledgedAt, acknowledgedBy }`.
- Errors: 404 không tìm thấy; 409 `{ error: "payment_exception_not_in_manual_review" }`.
- Trình tự: `SELECT` full row theo Id; kiểm tra Status Pending và cờ/type review; nếu khác giá trị yêu cầu thì cập nhật hai cột acknowledgement và `SaveChanges`; sau đó insert audit action với paymentAttemptId. Nếu đã cùng trạng thái, trả response hiện có và không DML.

~~~sql
-- SQL tương đương minh họa khi trạng thái đổi.
SELECT * FROM payment_exceptions WHERE "Id" = @id;
UPDATE payment_exceptions
SET "ManualReviewAcknowledgedAt" = @acknowledgedAt,
    "ManualReviewAcknowledgedBy" = @actorUserId
WHERE "Id" = @id;
INSERT INTO audit_logs (id, actor_user_id, action, target_type, target_id,
                        metadata_json, ip_address, user_agent, created_at)
VALUES (@auditId, @actorId, @action, 'payment_exception', @id,
        @metadata, @ip, @userAgent, @now);
~~~

- Transaction/lock/rollback: không mở transaction/row lock; SaveChanges exception hoàn thành trước khi audit được ghi. Nếu audit thất bại, cập nhật acknowledgement đã commit và không tự rollback.
