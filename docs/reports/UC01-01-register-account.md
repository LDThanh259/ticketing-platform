# UC01-01 — Đăng ký tài khoản

## 1. Tóm tắt chức năng

Khách tạo tài khoản bằng email, mật khẩu, tên hiển thị tùy chọn và phiên bản điều khoản. Hệ thống tạo credential trong auth.users, hồ sơ pending trong public.users và email xác nhận trong outbox; có thể gán role customer nếu role đã được seed. Transaction bao credential, hồ sơ và outbox; role assignment gọi service riêng nên tính atomic chung cần xác nhận.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-01 |
| Name | Đăng ký tài khoản |
| Description | Tạo credential chưa xác nhận và yêu cầu gửi email xác nhận. |
| Actors | Khách chưa đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/register |
| Preconditions | Email, password, termsVersion được gửi; Identity DB khả dụng. |
| Postconditions | Account pending; outbox có email confirmation; response không tiết lộ email trùng. |
| Basic flow | Validate trường bắt buộc → normalize email → kiểm tra trùng → tạo auth user → tạo public user → gán customer role nếu có → enqueue confirmation/profile event → commit. |
| Alternative flow | Email đã có hoặc race duplicate: trả accepted trung tính. |
| Exception flow | Input/password policy lỗi: 400; lỗi DB/outbox rollback transaction. |
| Business rules | email_confirmed=false, public status=pending; password chỉ lưu dạng Identity hash; email gửi bất đồng bộ. |
| Non-functional requirements | Chống account enumeration; SMTP không chạy trong request transaction. |

## 3. Sequence diagram

![UC01-01 — Đăng ký tài khoản](../diagrams/sequence/by-usecase/seq-UC01-01.png)

File chỉnh sửa: [seq-UC01-01.drawio](../diagrams/sequence/by-usecase/seq-UC01-01.drawio).

## 4. Bảng dữ liệu liên quan

### auth.users — credential; UserManager dùng full entity

| Cột | Kiểu | Mô tả/ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_name, normalized_user_name | varchar(256) | Username và normalized username |
| email, normalized_email | varchar(256) | Email; normalized_email có partial UNIQUE |
| email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled | boolean | Trạng thái Identity; NOT NULL |
| password_hash, security_stamp, concurrency_stamp | text NULL | Hash/stamp bảo mật |
| phone_number | varchar(256) NULL | Điện thoại |
| lockout_end | timestamptz NULL | Thời điểm hết khóa |
| access_failed_count | integer | Bộ đếm thất bại; NOT NULL |
| legacy_keycloak_subject | varchar(512) NULL | Partial UNIQUE nếu có |
| password_reset_required | boolean | NOT NULL; default true |
| created_at, updated_at | timestamptz | Default now() |

### public.users — hồ sơ ứng dụng

| Cột | Kiểu | Mô tả/ràng buộc |
|---|---|---|
| id | uuid | PK, đồng nhất với credential ID |
| external_subject | text | NOT NULL, UNIQUE |
| email, display_name | text NULL | Hồ sơ |
| status | text | NOT NULL default active; CHECK active/locked/banned/disabled/pending |
| security_stamp | text NULL | Identity stamp mirror |
| locked_until | timestamptz NULL | Hết lock |
| lock_reason, ban_reason | text NULL | Lý do |
| failed_login_count | integer | NOT NULL default 0 |
| last_failed_login_at, last_login_at | timestamptz NULL | Thời điểm |
| row_version | integer | NOT NULL default 1 |
| created_at, updated_at | timestamptz | NOT NULL; updated_at default now() |

### public.outbox_events — email và profile event

id uuid PK; event_type text NOT NULL; payload_json jsonb NOT NULL; status text NOT NULL default pending, CHECK pending/published/failed; retry_count integer NOT NULL default 0; created_at timestamptz NOT NULL; published_at timestamptz NULL; index (status, created_at).

## 5. Mapping hành động người dùng và database

### 5.1 Đăng ký → POST /api/v1/account/register

- Handler: AccountController.Register → AccountService.RegisterAsync.
- Access: Anonymous.
- Request: { email, password, displayName?, termsVersion }.
- Response: accepted action envelope, không trả password/token.
- Lỗi: 400 nếu thiếu trường hoặc password policy fail; email trùng vẫn accepted.
- Đọc/ghi theo thứ tự: SELECT normalized email; INSERT auth.users qua UserManager; INSERT public.users với status pending; gán role customer nếu có; INSERT outbox confirmation và profile event.

    SELECT 1 FROM auth.users WHERE normalized_email = @normalized_email;
-- UserManager.CreateAsync persists auth.users, including normalized email and password hash.
    INSERT INTO public.users (id, external_subject, email, display_name, status, created_at, updated_at)
    VALUES (@id, @id, @email, @name, 'pending', now(), now());
-- Outbox repository enqueues confirmation and profile-change events in the registration transaction.

- Transaction/lock/rollback: transaction bao credential, public profile và outbox; customer role qua IUserRoleService/connection riêng nên atomicity chung cần xác nhận. Lỗi trước commit rollback transaction đăng ký.
