# UC03-05 — Mở khóa tài khoản

## 1. Tóm tắt chức năng

Admin gỡ trạng thái lock của user. Service đổi locked sang active, xóa locked_until/lock_reason, tăng version và ghi audit trong transaction; trạng thái active vốn đã thì idempotent, còn banned/disabled bị conflict. Cache quyền bị invalidated sau mutation.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-05 |
| Name | Mở khóa tài khoản |
| Description | Khôi phục user locked thành active. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/unlock |
| Preconditions | Authenticated, MFA, identity.users.lock.global. |
| Postconditions | User active và lock fields cleared; audit nếu có thay đổi. |
| Basic flow | BEGIN → conditional UPDATE theo status → audit nếu affected → commit → invalidate permission cache. |
| Alternative flow | User đã active: no-op; banned/disabled: conflict. |
| Exception flow | 404 user; 409 không thể unlock banned/disabled; transaction error rollback. |
| Business rules | Chỉ gỡ lock; không gỡ ban/disable. |
| Non-functional requirements | Update/audit cùng transaction. |

## 3. Sequence diagram

![UC03-05 — Mở khóa tài khoản](../diagrams/sequence/by-usecase/seq-UC03-05.png)

File chỉnh sửa: [seq-UC03-05.drawio](../diagrams/sequence/by-usecase/seq-UC03-05.drawio).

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

### 5.1 Unlock → POST /api/v1/identity/users/{id:guid}/unlock

- Handler: AdminUsersController.Unlock → IUserAdminService.UnlockAsync.
- Access: identity.users.lock.global + PrivilegedMfa.
- Request: id route; không body.
- Response: 200 UserDto.
- Lỗi: 404 user; 409 banned/disabled.
- Đọc/ghi: conditional UPDATE users status active, clear locked_until/lock_reason, update timestamp/version; audit user.unlock khi affected.

    UPDATE users SET status='active', locked_until=NULL, lock_reason=NULL, updated_at=now(),
      row_version=row_version+1 WHERE id=@id AND status NOT IN ('banned','disabled') AND status<>'active';
-- Audit service writes user.unlock to public.audit_logs in the same transaction when a row changes.

- Transaction/lock/rollback: PostgreSQL transaction bao UPDATE/audit; no-op khi status active; cache invalidation sau commit.
