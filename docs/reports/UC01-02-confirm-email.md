# UC01-02 — Xác nhận địa chỉ email

## 1. Tóm tắt chức năng

Người dùng xác nhận email bằng userId và token nhận từ email. Identity xác minh token, cập nhật auth.users.email_confirmed và chuyển public.users.status sang active trong cùng transaction. Token sai, hết hạn, user không có hoặc email đã xác nhận đều đi theo nhánh invalid token.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-02 |
| Name | Xác nhận địa chỉ email |
| Description | Xác minh token và kích hoạt hồ sơ ứng dụng. |
| Actors | Người dùng chưa xác nhận email. |
| Priority | Must have |
| Trigger | POST /api/v1/account/confirm-email |
| Preconditions | Có userId và token confirmation. |
| Postconditions | Credential email confirmed và public status active. |
| Basic flow | Mở transaction → nạp user → kiểm tra token → cập nhật Identity → cập nhật public status → commit. |
| Alternative flow | Không có nhánh thành công thay thế. |
| Exception flow | Token rỗng/sai/hết hạn, user không có hoặc đã confirmed: invalid confirmation result; DB lỗi rollback. |
| Business rules | Chỉ cập nhật public status sau khi UserManager xác nhận thành công. |
| Non-functional requirements | Không trả credential fields; cả hai bảng cùng transaction. |

## 3. Sequence diagram

![UC01-02 — Xác nhận địa chỉ email](../diagrams/sequence/by-usecase/seq-UC01-02.png)

File chỉnh sửa: [seq-UC01-02.drawio](../diagrams/sequence/by-usecase/seq-UC01-02.drawio).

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

### public.users
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| external_subject | text | NOT NULL, UNIQUE |
| email, display_name | text NULL | Hồ sơ người dùng |
| status | text | NOT NULL, DEFAULT active; CHECK active/locked/banned/disabled/pending |
| security_stamp | text NULL | Stamp bảo mật mirror |
| locked_until | timestamptz NULL | Hạn khóa |
| lock_reason, ban_reason | text NULL | Lý do khóa/cấm |
| failed_login_count | integer | NOT NULL, DEFAULT 0 |
| last_failed_login_at, last_login_at | timestamptz NULL | Thời điểm đăng nhập |
| row_version | integer | NOT NULL, DEFAULT 1 |
| created_at, updated_at | timestamptz | NOT NULL; updated_at DEFAULT now() |

## 5. Mapping hành động người dùng và database

### 5.1 Xác nhận email → POST /api/v1/account/confirm-email

- Handler: AccountController.ConfirmEmail → AccountService.ConfirmEmailAsync.
- Access: Anonymous.
- Request: { userId, token }.
- Response: 200 action envelope.
- Lỗi: invalid confirmation result nếu token/user không hợp lệ; body/status qua ApiProblem mapping.
- Đọc/ghi: SELECT auth.users theo ID; UserManager kiểm tra token và cập nhật email_confirmed; UPDATE public.users status/updated_at.

    UPDATE auth.users SET email_confirmed = true WHERE id = @id;
    UPDATE public.users SET status = 'active', updated_at = now() WHERE id = @id;

- Transaction/lock/rollback: transaction bắt đầu trước khi nạp user; bao hai cập nhật. Invalid token không commit; lỗi lưu rollback.
