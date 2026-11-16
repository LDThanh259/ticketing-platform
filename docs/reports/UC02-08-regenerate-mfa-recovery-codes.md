# UC02-08 — Tạo lại mã khôi phục MFA

## 1. Tóm tắt chức năng

Người dùng có MFA bật và strong authentication gần đây thay recovery codes hiện tại. Identity phát đúng 10 mã mới và thay dữ liệu cũ trong token store; API ghi audit rồi trả các mã mới một lần. UserId chỉ lấy từ claims.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC02-08 |
| Name | Tạo lại mã khôi phục MFA |
| Description | Thay thế recovery codes của actor. |
| Actors | Người dùng đăng nhập, MFA bật, strong auth gần đây. |
| Priority | Must have |
| Trigger | POST /api/v1/account/mfa/recovery-codes/regenerate |
| Preconditions | User tồn tại; recentStrongAuth=true; MFA enabled. |
| Postconditions | 10 recovery codes mới được lưu; codes cũ mất hiệu lực; audit ghi nhận. |
| Basic flow | Lấy actor/strong-auth → kiểm tra user/MFA → generate 10 codes → audit → response. |
| Alternative flow | Không có. |
| Exception flow | 401 actor lỗi; 403 nếu user không tồn tại, strong auth yếu hoặc MFA tắt. |
| Business rules | Mã cũ bị thay; mã mới chỉ xuất hiện trong response thành công. |
| Non-functional requirements | Không log plaintext codes; không transaction được khai báo. |

## 3. Sequence diagram

![UC02-08 — Tạo lại mã khôi phục MFA](../diagrams/sequence/by-usecase/seq-UC02-08.png)

File chỉnh sửa: [seq-UC02-08.drawio](../diagrams/sequence/by-usecase/seq-UC02-08.drawio).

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

### 5.1 Regenerate → POST /api/v1/account/mfa/recovery-codes/regenerate

- Handler: AccountController.RegenerateRecoveryCodes → AccountService.RegenerateRecoveryCodesAsync.
- Access: [Authorize] + recent strong auth.
- Request: không body.
- Response: 200 { recoveryCodes: [10 mã] }.
- Lỗi: 401 actor lỗi; 403 MFA verification required.
- Đọc/ghi: SELECT auth.users; Identity thay recovery rows trong auth.user_tokens; INSERT audit_logs action mfa.recovery_codes.regenerate.

    DELETE FROM auth.user_tokens WHERE user_id=@actor AND login_provider=@provider AND name LIKE @recovery_prefix;
-- UserManager replaces recovery-token rows in auth.user_tokens.
-- Audit service writes mfa.recovery_codes.regenerate to public.audit_logs.

- Transaction/lock/rollback: service không mở transaction chung; atomicity giữa replacement codes và audit cần xác nhận.
