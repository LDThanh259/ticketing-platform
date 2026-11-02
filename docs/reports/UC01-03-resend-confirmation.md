# UC01-03 — Gửi lại email xác nhận

## 1. Tóm tắt chức năng

Khách yêu cầu gửi lại email xác nhận bằng địa chỉ email. API chuẩn hóa email, chỉ enqueue khi credential tồn tại và chưa confirmed; các nhánh khác vẫn trả accepted để tránh account enumeration. Event được gửi qua outbox worker, không gửi SMTP đồng bộ.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-03 |
| Name | Gửi lại email xác nhận |
| Description | Tạo lại confirmation token và enqueue email nếu account còn pending. |
| Actors | Khách chưa đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/resend-confirmation |
| Preconditions | API Identity và outbox khả dụng. |
| Postconditions | Account đủ điều kiện có confirmation request trong outbox; response luôn chung. |
| Basic flow | Chuẩn hóa email → tìm user → nếu chưa confirmed thì tạo token và enqueue confirmation/profile event → accepted. |
| Alternative flow | Email rỗng, không tồn tại hoặc đã confirmed: không enqueue, vẫn accepted. |
| Exception flow | Lỗi DB/outbox trả lỗi hệ thống; không lộ trạng thái account. |
| Business rules | Chỉ resend cho user chưa confirmed. |
| Non-functional requirements | Chống account enumeration; delivery bất đồng bộ. |

## 3. Sequence diagram

![UC01-03 — Gửi lại email xác nhận](../diagrams/sequence/by-usecase/seq-UC01-03.png)

File chỉnh sửa: [seq-UC01-03.drawio](../diagrams/sequence/by-usecase/seq-UC01-03.drawio).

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

### 5.1 Resend confirmation → POST /api/v1/account/resend-confirmation

- Handler: AccountController.ResendConfirmation → AccountService.ResendConfirmationAsync.
- Access: Anonymous.
- Request: { email }.
- Response: accepted action envelope for all email values.
- Lỗi: email không tồn tại không được phân biệt; hạ tầng lỗi theo error handler chung.
- Đọc/ghi: SELECT full auth.users WHERE normalized_email=@email; nếu EmailConfirmed=false thì tạo Identity token, INSERT outbox confirmation event và profile-change event.

    SELECT * FROM auth.users WHERE normalized_email = @normalized_email;
    INSERT INTO public.outbox_events (id,event_type,payload_json,status,retry_count,created_at)
    VALUES (@id,'identity.email_confirmation_requested',@payload,'pending',0,now());

- Transaction/lock/rollback: không có transaction tường minh bao query và enqueue; không lock. Các outbox writes không được handler bao chung trong AuthDbContext transaction.
