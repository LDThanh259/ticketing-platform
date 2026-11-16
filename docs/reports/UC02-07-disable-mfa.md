# UC02-07 — Tắt xác thực hai bước

## 1. Tóm tắt chức năng

Người dùng tắt MFA sau khi strong authentication gần đây được xác nhận. Service yêu cầu user tồn tại và MFA đang bật, cập nhật flag tắt, reset authenticator key và ghi audit mfa.disable. Nếu strong auth không đủ hoặc MFA đã tắt thì không thực hiện mutation.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC02-07 |
| Name | Tắt xác thực hai bước |
| Description | Vô hiệu hóa MFA cho actor hiện tại. |
| Actors | Người dùng đăng nhập có recent strong auth. |
| Priority | Must have |
| Trigger | POST /api/v1/account/mfa/disable |
| Preconditions | Authenticated; strong auth true; MFA enabled. |
| Postconditions | MFA disabled; authenticator key reset; audit mfa.disable. |
| Basic flow | Lấy actor/strong-auth → nạp user → kiểm tra MFA → disable flag → reset key → audit. |
| Alternative flow | MFA đã tắt: 409. |
| Exception flow | 401 actor thiếu; 403 strong auth không đạt; 409 MFA chưa bật. |
| Business rules | Actor lấy từ claims; strong-auth tính từ auth strength, không từ request. |
| Non-functional requirements | Secret key được xóa/reset; service không khai báo transaction chung. |

## 3. Sequence diagram

![UC02-07 — Tắt xác thực hai bước](../diagrams/sequence/by-usecase/seq-UC02-07.png)

File chỉnh sửa: [seq-UC02-07.drawio](../diagrams/sequence/by-usecase/seq-UC02-07.drawio).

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

### 5.1 Disable MFA → POST /api/v1/account/mfa/disable

- Handler: AccountController.DisableMfa → AccountService.DisableMfaAsync.
- Access: [Authorize] và recent strong-auth evaluator.
- Request: không body.
- Response: 200 action envelope.
- Lỗi: 401 actor lỗi; 403 MFA verification required; 409 MFA is not enabled.
- Đọc/ghi: SELECT auth.users; UPDATE two_factor_enabled=false; reset authenticator token in auth.user_tokens; INSERT audit_logs action mfa.disable.

    UPDATE auth.users SET two_factor_enabled=false WHERE id=@actor;
    DELETE FROM auth.user_tokens WHERE user_id=@actor AND login_provider=@provider AND name=@authenticator_name;
-- UserManager disables two-factor and resets the authenticator key in the Identity store.
-- AuditLogService writes the mfa.disable event to public.audit_logs.

- Transaction/lock/rollback: không có transaction tường minh bao cập nhật flag, reset key và audit; có thể có partial state nếu bước sau lỗi.
