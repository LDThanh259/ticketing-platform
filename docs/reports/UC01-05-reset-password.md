# UC01-05 — Đặt lại mật khẩu

## 1. Tóm tắt chức năng

Người nhận reset token đặt mật khẩu mới. UserManager kiểm tra token và password policy, xóa cờ password-reset-required, enqueue sự kiện password-changed trong transaction. Sau commit, hệ thống revoke session hiện tại của user và ghi audit; lỗi hậu commit không thể đảo password đã đổi.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-05 |
| Name | Đặt lại mật khẩu |
| Description | Đổi credential bằng token reset đã gửi qua email. |
| Actors | Người nhận email password reset. |
| Priority | Must have |
| Trigger | POST /api/v1/account/reset-password |
| Preconditions | Request có userId, token, newPassword; token còn hiệu lực. |
| Postconditions | Password hash đổi, forced-reset flag được clear; session bị revoke hậu commit. |
| Basic flow | Nạp user → transaction → xác nhận token/đặt password → clear reset flag → outbox password-changed → commit → revoke sessions/audit. |
| Alternative flow | Password policy error trả validation; token invalid trả password-reset-invalid. |
| Exception flow | Lỗi trước commit rollback credential/outbox; lỗi revoke/audit sau commit không undo password. |
| Business rules | Không lưu raw password; tất cả session của user bị revoke sau đổi. |
| Non-functional requirements | Password/outbox atomic; session invalidation là side effect hậu transaction. |

## 3. Sequence diagram

![UC01-05 — Đặt lại mật khẩu](../diagrams/sequence/by-usecase/seq-UC01-05.png)

File chỉnh sửa: [seq-UC01-05.drawio](../diagrams/sequence/by-usecase/seq-UC01-05.drawio).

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

### public.sessions
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| id_hash | text | NOT NULL, UNIQUE; hash session id |
| user_id, guest_id | uuid NULL | CHECK yêu cầu đúng một owner |
| external_subject | text NULL | Subject từ provider |
| auth_strength | text | NOT NULL, DEFAULT oidc |
| access_token_encrypted, refresh_token_encrypted, id_token_encrypted | text NULL | Token được mã hóa |
| csrf_token_hash | text NULL | Hash CSRF token |
| expires_at | timestamptz | NOT NULL |
| revoked_at | timestamptz NULL | NULL khi chưa thu hồi |
| last_seen_at, created_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| Index | — | Unique id_hash; partial indexes phục vụ session active và user |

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

### 5.1 Reset password → POST /api/v1/account/reset-password

- Handler: AccountController.ResetPassword → AccountService.ResetPasswordAsync.
- Access: Anonymous token flow.
- Request: { userId, token, newPassword }.
- Response: 200 action envelope.
- Lỗi: invalid user/token → PasswordResetInvalid; password policy → ValidationError.
- Đọc/ghi theo thứ tự: SELECT auth.users; BEGIN; UserManager đổi hash/security stamp; clear password_reset_required; INSERT outbox identity.password_changed; COMMIT; UPDATE sessions revoke; INSERT audit_logs.

    UPDATE auth.users SET password_hash=@hash, security_stamp=@stamp,
        password_reset_required=false, updated_at=now() WHERE id=@id;
-- Transactional outbox repository enqueues identity.password_changed in the active password-reset transaction.
    UPDATE public.sessions SET revoked_at=@now WHERE user_id=@id AND revoked_at IS NULL;

- Transaction/lock/rollback: credential flag/outbox trong transaction. Session revoke và audit sau commit; lỗi transaction rollback, hậu xử lý lỗi không rollback credential.
