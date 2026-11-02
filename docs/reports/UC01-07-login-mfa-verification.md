# UC01-07 — Xác thực đăng nhập bằng OTP / recovery code

## 1. Tóm tắt chức năng

Người dùng hoàn tất password-login challenge bằng OTP authenticator hoặc recovery code. Challenge bị tiêu thụ một lần và hết hạn sau 5 phút; sau xác thực thành công, hệ thống ghi audit và cấp cookie auth_strength=mfa. Challenge/code sai không cấp cookie.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-07 |
| Name | Xác thực đăng nhập bằng OTP / recovery code |
| Description | Hoàn tất challenge đăng nhập bằng yếu tố thứ hai. |
| Actors | Người đã có MFA challenge. |
| Priority | Must have |
| Trigger | POST /api/v1/account/login/mfa |
| Preconditions | Challenge tồn tại, chưa dùng, chưa hết hạn; account còn tồn tại. |
| Postconditions | Challenge tiêu thụ; thành công tạo cookie và audit mfa.login. |
| Basic flow | Redeem challenge → nạp user → kiểm tra OTP → nếu sai kiểm tra recovery code → audit → cấp cookie MFA. |
| Alternative flow | OTP sai nhưng recovery code hợp lệ thì sign-in thành công. |
| Exception flow | Challenge hết hạn/đã dùng, user không có hoặc code sai: 401 LoginFailed. |
| Business rules | Challenge single-use; recovery code tiêu thụ khi dùng. |
| Non-functional requirements | Không log OTP/recovery code; challenge lưu in-memory. |

## 3. Sequence diagram

![UC01-07 — Xác thực đăng nhập bằng OTP / recovery code](../diagrams/sequence/by-usecase/seq-UC01-07.png)

File chỉnh sửa: [seq-UC01-07.drawio](../diagrams/sequence/by-usecase/seq-UC01-07.drawio).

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

### public.audit_logs
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| actor_user_id | uuid NULL | FK public.users(id) ON DELETE SET NULL |
| action | text | NOT NULL |
| target_type, target_id | text NULL | Loại và ID đối tượng |
| metadata_json | jsonb NULL | Metadata sự kiện |
| ip_address, user_agent | text NULL | Thông tin request |
| created_at | timestamptz | NOT NULL; index theo actor/thời gian |

## 5. Mapping hành động người dùng và database

### 5.1 Verify challenge → POST /api/v1/account/login/mfa

- Handler: AccountController.VerifyLoginMfa → AccountService.VerifyLoginMfaAsync.
- Access: Anonymous challenge flow.
- Request: { challengeId, code }.
- Response: 200 continueUrl và auth cookie khi thành công.
- Lỗi: 401 LoginFailed nếu challenge, user hoặc code không hợp lệ.
- Đọc/ghi: consume challenge khỏi memory; SELECT auth.users; verify OTP; nếu không hợp lệ dùng recovery code provider trên auth.user_tokens; INSERT audit_logs action mfa.login.

    SELECT * FROM auth.users WHERE id=@user_id;
    DELETE FROM auth.user_tokens WHERE user_id=@user_id AND login_provider=@provider AND name=@recovery_code_name;
-- Audit service writes action mfa.login to public.audit_logs after successful MFA verification.

- Transaction/lock/rollback: không có transaction application bao challenge, recovery redemption và audit; challenge đã bị remove ngay cả khi code sai.
