# UC01-06 — Đăng nhập bằng email và mật khẩu

## 1. Tóm tắt chức năng

Người dùng xác thực email/password. Chỉ account đã xác nhận email và không lockout mới có thể đăng nhập; password sai cập nhật bộ đếm Identity. Nếu MFA bật, API trả 202 với challenge 5 phút; nếu không thì cấp local authentication cookie với auth_strength=password.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-06 |
| Name | Đăng nhập bằng email và mật khẩu |
| Description | Xác thực local credential và khởi tạo login hoặc MFA challenge. |
| Actors | Khách chưa đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/login |
| Preconditions | Email/password gửi trong request; continueUrl nếu có là relative path hợp lệ. |
| Postconditions | Tạo auth cookie hoặc challenge MFA; không tạo public BFF session trong handler local này. |
| Basic flow | Normalize email → kiểm tra confirmed/lockout/password → cập nhật failure count → nếu MFA enabled tạo challenge; nếu không cấp cookie. |
| Alternative flow | MFA required trả 202, challengeId và continueUrl. |
| Exception flow | continueUrl sai: 400; thông tin sai/user locked/chưa confirmed: 401 LoginFailed. |
| Business rules | Challenge single-use, hết hạn 5 phút; lỗi account dùng response chung. |
| Non-functional requirements | Không lưu challenge vào DB; không log password. |

## 3. Sequence diagram

![UC01-06 — Đăng nhập bằng email và mật khẩu](../diagrams/sequence/by-usecase/seq-UC01-06.png)

File chỉnh sửa: [seq-UC01-06.drawio](../diagrams/sequence/by-usecase/seq-UC01-06.drawio).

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

## 5. Mapping hành động người dùng và database

### 5.1 Password login → POST /api/v1/account/login

- Handler: AccountController.Login → AccountService.LoginAsync.
- Access: Anonymous.
- Request: { email, password, continueUrl? }.
- Response: 200 continueUrl nếu login trực tiếp; 202 { mfaRequired, challengeId, continueUrl } nếu cần OTP.
- Lỗi: 400 invalid continueUrl; 401 LoginFailed cho credential/confirmed/lockout failure.
- Đọc/ghi: SELECT auth.users WHERE normalized_email; password fail tăng access_failed_count; pass thành công reset counter; MFA challenge lưu trong MfaChallengeStore memory; login trực tiếp phát cookie.

    SELECT * FROM auth.users WHERE normalized_email=@normalized_email;
    UPDATE auth.users SET access_failed_count=access_failed_count+1 WHERE id=@id;

- Transaction/lock/rollback: không có transaction nghiệp vụ riêng; UserManager lưu bộ đếm theo thao tác. Challenge in-memory 5 phút; cookie sign-in không ghi public.sessions.
