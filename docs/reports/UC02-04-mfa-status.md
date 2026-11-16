# UC02-04 — Xem trạng thái xác thực hai bước

## 1. Tóm tắt chức năng

Người dùng xem MFA đang bật hay tắt cho account hiện tại. Controller lấy user ID từ claims, xác nhận profile user tồn tại rồi đọc TwoFactorEnabled qua Identity store. Use case chỉ đọc, không mở transaction ghi hay khóa dòng.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC02-04 |
| Name | Xem trạng thái xác thực hai bước |
| Description | Trả cờ MFA của actor hiện tại. |
| Actors | Người dùng đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/v1/account/mfa/status |
| Preconditions | Actor authenticated và user tồn tại. |
| Postconditions | Trả enabled; database không đổi. |
| Basic flow | Lấy subject → kiểm tra user → đọc TwoFactorEnabled → trả response. |
| Alternative flow | Không có. |
| Exception flow | 401 thiếu actor; 404 UserNotFound nếu profile không thấy. |
| Business rules | UserId lấy từ claims, không nhận từ request. |
| Non-functional requirements | SELECT only; không có DML cần rollback. |

## 3. Sequence diagram

![UC02-04 — Xem trạng thái xác thực hai bước](../diagrams/sequence/by-usecase/seq-UC02-04.png)

File chỉnh sửa: [seq-UC02-04.drawio](../diagrams/sequence/by-usecase/seq-UC02-04.drawio).

## 4. Bảng dữ liệu liên quan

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

## 5. Mapping hành động người dùng và database

### 5.1 Đọc MFA status → GET /api/v1/account/mfa/status

- Handler: AccountController.GetMfaStatus → AccountService.IsMfaEnabledAsync.
- Access: [Authorize].
- Request: không body.
- Response: 200 { enabled: boolean }.
- Lỗi: 401 subject không hợp lệ; 404 profile user không tồn tại.
- Đọc: public.users lookup để xác nhận account; auth.users theo actor ID để đọc two_factor_enabled.

    SELECT id FROM public.users WHERE id=@actor;
    SELECT * FROM auth.users WHERE id=@actor;

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc DML.
