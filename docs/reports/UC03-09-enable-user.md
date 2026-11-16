# UC03-09 — Kích hoạt lại tài khoản

## 1. Tóm tắt chức năng

Admin kích hoạt lại user disabled/locked. Service chuyển status về active và xóa lock state; user đang active là idempotent, user banned phải được unban trước. Khi có thay đổi, audit được ghi trong transaction và cache được invalidate.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-09 |
| Name | Kích hoạt lại tài khoản |
| Description | Khôi phục account không bị ban sang active. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/enable |
| Preconditions | Authenticated, MFA, identity.users.ban.global. |
| Postconditions | Status active và lock fields cleared; audit nếu có mutation. |
| Basic flow | Conditional update status/lock fields → audit nếu updated → commit → invalidate cache. |
| Alternative flow | Active: no-op; banned: conflict yêu cầu unban trước. |
| Exception flow | 404 user; 409 target banned; DB/audit rollback. |
| Business rules | Enable không tự gỡ ban. |
| Non-functional requirements | Conditional transition idempotent. |

## 3. Sequence diagram

![UC03-09 — Kích hoạt lại tài khoản](../diagrams/sequence/by-usecase/seq-UC03-09.png)

File chỉnh sửa: [seq-UC03-09.drawio](../diagrams/sequence/by-usecase/seq-UC03-09.drawio).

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

### 5.1 Enable → POST /api/v1/identity/users/{id:guid}/enable

- Handler: AdminUsersController.Enable → IUserAdminService.EnableAsync.
- Access: identity.users.ban.global + PrivilegedMfa.
- Request: id route; không body.
- Response: 200 UserDto.
- Lỗi: 404 user; 409 nếu status banned.
- Đọc/ghi: UPDATE users thành active, clear locked_until/lock_reason, bump version nếu user không active và không banned; audit user.enable nếu updated.

    UPDATE users SET status='active', locked_until=NULL, lock_reason=NULL,
      updated_at=now(), row_version=row_version+1 WHERE id=@id AND status<>'active' AND status<>'banned';
-- Audit service writes user.enable to public.audit_logs in the same transaction when a row changes.

- Transaction/lock/rollback: update/audit transaction; no-op nếu active; cache invalidation sau mutation.
