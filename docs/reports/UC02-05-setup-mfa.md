# UC02-05 — Thiết lập khóa xác thực hai bước

## 1. Tóm tắt chức năng

Người dùng authenticated tạo authenticator shared key và otpauth URI. Service từ chối nếu MFA đang bật; nếu chưa thì reset key trong Identity token store và trả secret để cấu hình app authenticator. MFA vẫn chưa enabled cho tới khi OTP được xác nhận ở UC02-06.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC02-05 |
| Name | Thiết lập khóa xác thực hai bước |
| Description | Sinh secret/URI MFA đang chờ xác nhận. |
| Actors | Người dùng đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/mfa/setup |
| Preconditions | Actor authenticated; user có; MFA chưa bật. |
| Postconditions | Authenticator key được cập nhật; TwoFactorEnabled vẫn false. |
| Basic flow | Nạp user → kiểm tra MFA flag → reset/get key → tạo otpauth URI → trả key/URI. |
| Alternative flow | MFA đã bật: 409. |
| Exception flow | 401 thiếu actor; validation errors nếu account không hợp lệ. |
| Business rules | Setup không tự bật MFA; cần OTP confirm. |
| Non-functional requirements | Secret chỉ trả cho actor; API authenticated. |

## 3. Sequence diagram

![UC02-05 — Thiết lập khóa xác thực hai bước](../diagrams/sequence/by-usecase/seq-UC02-05.png)

File chỉnh sửa: [seq-UC02-05.drawio](../diagrams/sequence/by-usecase/seq-UC02-05.drawio).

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

### auth.user_tokens
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| user_id | uuid | PK ghép; FK auth.users(id) ON DELETE CASCADE |
| login_provider, name | varchar(128) | PK ghép; loại và tên token |
| value | text NULL | Authenticator key hoặc recovery-code payload do Identity token provider lưu |

## 5. Mapping hành động người dùng và database

### 5.1 Setup MFA → POST /api/v1/account/mfa/setup

- Handler: AccountController.SetupMfa → AccountService.SetupMfaAsync.
- Access: [Authorize].
- Request: không body.
- Response: 200 { sharedKey, authenticatorUri }.
- Lỗi: 401 actor/user invalid; 409 MFA already enabled.
- Đọc/ghi: SELECT auth.users; kiểm tra two_factor_enabled; Identity reset/create authenticator key trong auth.user_tokens; trả otpauth URI.

    SELECT * FROM auth.users WHERE id=@actor;
    INSERT INTO auth.user_tokens (user_id,login_provider,name,value) VALUES (@actor,@provider,@key_name,@secret)
    ON CONFLICT (user_id,login_provider,name) DO UPDATE SET value=EXCLUDED.value;

- Transaction/lock/rollback: service không mở transaction tường minh; key save qua UserManager. Nhánh invalid không ghi.
