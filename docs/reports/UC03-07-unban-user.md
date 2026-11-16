# UC03-07 — Gỡ cấm tài khoản

## 1. Tóm tắt chức năng

Admin gỡ ban bằng cách chuyển user status banned về active và xóa ban_reason. Nếu user không ở trạng thái banned thì service trả trạng thái hiện có như idempotent no-op. Audit chỉ ghi khi có row được cập nhật; cache invalidation chạy sau thao tác.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-07 |
| Name | Gỡ cấm tài khoản |
| Description | Khôi phục user banned thành active. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/unban |
| Preconditions | Authenticated, MFA, identity.users.ban.global. |
| Postconditions | Nếu target banned thì active và reason cleared. |
| Basic flow | Transaction conditional update → audit nếu affected → commit → invalidate cache. |
| Alternative flow | Target không banned: trả DTO hiện tại, không audit mutation. |
| Exception flow | 404 user; DB/audit errors rollback. |
| Business rules | Gỡ ban không giữ ban_reason. |
| Non-functional requirements | Conditional update idempotent. |

## 3. Sequence diagram

![UC03-07 — Gỡ cấm tài khoản](../diagrams/sequence/by-usecase/seq-UC03-07.png)

File chỉnh sửa: [seq-UC03-07.drawio](../diagrams/sequence/by-usecase/seq-UC03-07.drawio).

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

### 5.1 Unban → POST /api/v1/identity/users/{id:guid}/unban

- Handler: AdminUsersController.Unban → IUserAdminService.UnbanAsync.
- Access: identity.users.ban.global + PrivilegedMfa.
- Request: id route; không body.
- Response: 200 UserDto.
- Lỗi: 404 user.
- Đọc/ghi: UPDATE users status active, ban_reason NULL, updated_at/version nếu status=banned; audit user.unban nếu affected.

    UPDATE users SET status='active', ban_reason=NULL, updated_at=now(), row_version=row_version+1
    WHERE id=@id AND status='banned';
-- Audit service writes user.unban to public.audit_logs in the same transaction when a row changes.

- Transaction/lock/rollback: mutation/audit trong transaction; no-op nếu không banned; cache invalidation sau commit.
