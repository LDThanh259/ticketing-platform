# UC01-04 — Yêu cầu đặt lại mật khẩu

## 1. Tóm tắt chức năng

Khách yêu cầu reset password bằng email. API chỉ tạo reset token và password-reset outbox event nếu account tồn tại và email đã xác nhận. Response không phân biệt account đủ điều kiện với email không có, nhằm giảm khả năng dò account.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-04 |
| Name | Yêu cầu đặt lại mật khẩu |
| Description | Khởi tạo password reset qua email. |
| Actors | Khách chưa đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/forgot-password |
| Preconditions | API Identity và outbox hoạt động. |
| Postconditions | Account confirmed có password-reset event pending; mọi trường hợp trả accepted. |
| Basic flow | Normalize email → SELECT credential → nếu confirmed thì tạo token/enqueue → trả accepted. |
| Alternative flow | Email rỗng, user không tồn tại hoặc chưa confirmed: không enqueue. |
| Exception flow | Lỗi DB/outbox được xử lý như server error. |
| Business rules | Chỉ account đã xác nhận email được nhận reset token; token chuyển qua outbox, email xử lý async. |
| Non-functional requirements | Response trung tính, tránh account enumeration. |

## 3. Sequence diagram

![UC01-04 — Yêu cầu đặt lại mật khẩu](../diagrams/sequence/by-usecase/seq-UC01-04.png)

File chỉnh sửa: [seq-UC01-04.drawio](../diagrams/sequence/by-usecase/seq-UC01-04.drawio).

## 4. Bảng dữ liệu liên quan

### auth.users — Identity credential entity
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_name, normalized_user_name | varchar(256) | Tên đăng nhập; nullable theo Identity schema |
| email, normalized_email | varchar(256) | Email; normalized_email có partial UNIQUE |
| email_confirmed | boolean | NOT NULL |
| password_hash, security_stamp, concurrency_stamp | text NULL | Hash mật khẩu và stamp bảo mật/concurrency |
| phone_number | varchar(256) NULL | Số điện thoại |
| phone_number_confirmed, two_factor_enabled, lockout_enabled | boolean | NOT NULL |
| lockout_end | timestamptz NULL | Thời điểm kết thúc khóa |
| access_failed_count | integer | NOT NULL |
| legacy_keycloak_subject | varchar(512) NULL | Partial UNIQUE khi có giá trị |
| password_reset_required | boolean | NOT NULL, DEFAULT true |
| created_at, updated_at | timestamptz | Thời điểm tạo/cập nhật |

### public.outbox_events
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| event_type | text | NOT NULL |
| payload_json | jsonb | NOT NULL |
| status | text | NOT NULL, DEFAULT pending |
| retry_count | integer | NOT NULL, DEFAULT 0 |
| created_at | timestamptz | NOT NULL |
| published_at | timestamptz NULL | Thời điểm publish |
| Index | — | (status, created_at) cho worker |

## 5. Mapping hành động người dùng và database

### 5.1 Forgot password → POST /api/v1/account/forgot-password

- Handler: AccountController.ForgotPassword → AccountService.ForgotPasswordAsync.
- Access: Anonymous.
- Request: { email }.
- Response: accepted action envelope, không trả account existence.
- Lỗi: không có lỗi account-specific công khai; DB/outbox errors theo handler chung.
- Đọc/ghi: SELECT full auth.users theo normalized_email; nếu EmailConfirmed=true thì Identity tạo reset token và INSERT public.outbox_events.

    SELECT * FROM auth.users WHERE normalized_email = @normalized_email;
    INSERT INTO public.outbox_events (id,event_type,payload_json,status,retry_count,created_at)
    VALUES (@id,'identity.password_reset_requested',@payload,'pending',0,now());

- Transaction/lock/rollback: không có transaction tường minh giữa SELECT và outbox enqueue; không lock; mail gửi sau bởi outbox consumer.
