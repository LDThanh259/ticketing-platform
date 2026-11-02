# UC02-03 — Đổi mật khẩu

## 1. Tóm tắt chức năng

Người dùng đã đăng nhập đổi mật khẩu của chính mình. Target lấy từ subject claim, không lấy từ userId trong body; Identity xác minh current password/policy, cập nhật credential và enqueue password-changed trong transaction. Sau commit, session bị revoke và audit được ghi.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC02-03 |
| Name | Đổi mật khẩu |
| Description | Thay password hiện tại cho actor đã xác thực. |
| Actors | Người dùng đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/v1/account/change-password |
| Preconditions | Authentication thành công; actor có auth user; gửi current/new password. |
| Postconditions | Credential mới, session cũ revoked, audit/password-changed event được ghi. |
| Basic flow | Lấy actor từ claims → nạp credential → transaction → đổi password → update security stamp/outbox → commit → revoke sessions/audit. |
| Alternative flow | Body userId không làm thay đổi target; actor luôn lấy từ claims. |
| Exception flow | 401 subject thiếu; password sai/policy lỗi trả account validation result; DB lỗi rollback transaction. |
| Business rules | Password hiện tại phải đúng; session revoke sau khi đổi thành công. |
| Non-functional requirements | Password không lưu raw; session invalidation là side effect sau commit. |

## 3. Sequence diagram

![UC02-03 — Đổi mật khẩu](../diagrams/sequence/by-usecase/seq-UC02-03.png)

File chỉnh sửa: [seq-UC02-03.drawio](../diagrams/sequence/by-usecase/seq-UC02-03.drawio).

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

### 5.1 Đổi password → POST /api/v1/account/change-password

- Handler: AccountController.ChangePassword → AccountService.ChangePasswordAsync.
- Access: Authenticated; target từ subject claim.
- Request: { userId, currentPassword, newPassword }; userId body không được dùng để target user khác.
- Response: 200 action envelope.
- Lỗi: 401 subject lỗi; password/policy errors trả account problem.
- Đọc/ghi: nạp auth.users; UPDATE password hash/security stamp; INSERT outbox identity.password_changed; sau commit UPDATE public.sessions.revoked_at và INSERT audit_logs.

    UPDATE auth.users SET password_hash=@hash, security_stamp=@stamp, updated_at=now() WHERE id=@actor;
-- Transactional outbox repository enqueues identity.password_changed in the active password-change transaction.
    UPDATE public.sessions SET revoked_at=@now WHERE user_id=@actor AND revoked_at IS NULL;

- Transaction/lock/rollback: credential+outbox trong transaction; session revoke/audit sau commit. Lỗi trước commit rollback; hậu xử lý lỗi không hoàn tác password.
