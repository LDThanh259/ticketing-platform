# UC03-03 — Cập nhật thông tin người dùng

## 1. Tóm tắt chức năng

Admin cập nhật display name/email của user, với optimistic concurrency qua expectedRowVersion. Service trim tên, lowercase email, chỉ ghi giá trị không rỗng, tăng row_version và updated_at; audit user.update được ghi cùng transaction. Stale version không cập nhật row.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-03 |
| Name | Cập nhật thông tin người dùng |
| Description | Cập nhật email/display name của hồ sơ user. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | PATCH /api/v1/identity/users/{id:guid} |
| Preconditions | Authenticated, PrivilegedMfa, quyền identity.users.update.global. |
| Postconditions | Hồ sơ cập nhật, row_version tăng; audit user.update nếu có row update. |
| Basic flow | Load/update bằng ID+version → cập nhật nonblank fields/time/version → audit → commit → trả DTO. |
| Alternative flow | Field vắng/rỗng giữ giá trị hiện tại. |
| Exception flow | 404 user; 409 stale row version; DB/audit lỗi rollback. |
| Business rules | Email trim/lowercase; displayName trim; expectedRowVersion bắt buộc để tránh lost update. |
| Non-functional requirements | Update và audit cùng transaction PostgreSQL. |

## 3. Sequence diagram

![UC03-03 — Cập nhật thông tin người dùng](../diagrams/sequence/by-usecase/seq-UC03-03.png)

File chỉnh sửa: [seq-UC03-03.drawio](../diagrams/sequence/by-usecase/seq-UC03-03.drawio).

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

### 5.1 Patch profile → PATCH /api/v1/identity/users/{id:guid}

- Handler: AdminUsersController.Update → IUserAdminService.UpdateAsync.
- Access: identity.users.update.global + PrivilegedMfa.
- Request: { displayName?, email?, expectedRowVersion }.
- Response: 200 updated UserDto.
- Lỗi: 404 user không tồn tại; 409 row version mismatch; 401/403 access.
- Đọc/ghi: BEGIN; UPDATE users với COALESCE/NULLIF theo field và email normalized; tăng row_version; nếu có row update thì INSERT audit_logs user.update; COMMIT.

    UPDATE users SET display_name=COALESCE(NULLIF(@display_name,''),display_name),
      email=COALESCE(NULLIF(@email,''),email), updated_at=now(), row_version=row_version+1
    WHERE id=@id AND row_version=@expected_row_version;

- Transaction/lock/rollback: service mở transaction; audit dùng cùng transaction. Stale version không match và trả conflict; exception trước commit rollback.
