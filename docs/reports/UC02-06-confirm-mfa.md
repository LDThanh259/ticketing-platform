# UC02-06 — Xác nhận bật xác thực hai bước

## 1. Tóm tắt chức năng

Người dùng xác nhận authenticator secret bằng OTP. Khi code hợp lệ, Identity bật TwoFactorEnabled và phát 10 recovery codes; audit mfa.enable được ghi sau đó. Recovery codes chỉ có trong response thành công.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC02-06 |
| Name | Xác nhận bật xác thực hai bước |
| Description | Xác minh OTP để bật MFA và phát recovery codes. |
| Actors | Người dùng đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/mfa/confirm |
| Preconditions | Authenticated; có authenticator key đã setup. |
| Postconditions | TwoFactorEnabled=true; recovery codes tạo mới; audit mfa.enable. |
| Basic flow | Nạp user → verify OTP → bật MFA → generate 10 codes → ghi audit → trả codes. |
| Alternative flow | Không có. |
| Exception flow | 401 actor lỗi; 400 user/code không hợp lệ. |
| Business rules | OTP dùng DefaultAuthenticatorProvider; recovery codes chỉ trả lần này. |
| Non-functional requirements | Không ghi/log code rõ; không có transaction tường minh bao toàn bộ bước. |

## 3. Sequence diagram

![UC02-06 — Xác nhận bật xác thực hai bước](../diagrams/sequence/by-usecase/seq-UC02-06.png)

File chỉnh sửa: [seq-UC02-06.drawio](../diagrams/sequence/by-usecase/seq-UC02-06.drawio).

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

### 5.1 Confirm MFA → POST /api/v1/account/mfa/confirm

- Handler: AccountController.ConfirmMfa → AccountService.ConfirmMfaAsync.
- Access: [Authorize].
- Request: { code }.
- Response: 200 { recoveryCodes: [...] }.
- Lỗi: 401 actor thiếu; 400 OTP/user invalid.
- Đọc/ghi: SELECT auth.users; verify token; UPDATE two_factor_enabled; tạo recovery token rows trong auth.user_tokens; INSERT audit_logs action mfa.enable.

    UPDATE auth.users SET two_factor_enabled=true WHERE id=@actor;
-- UserManager persists two_factor_enabled and recovery-token rows in auth.user_tokens.
-- Audit service writes mfa.enable to public.audit_logs after successful confirmation.

- Transaction/lock/rollback: AccountService không khai báo transaction bao cả enable/recovery/audit; tính atomic giữa các Identity writes và audit cần xác nhận.
