# UC06-09 — Gỡ vai trò thành viên

## 1. Tóm tắt chức năng

Organization role manager thu hồi role assignment đúng user, role và organization. Service khóa user/role/org, xóa scoped grant, kiểm tra valid owner còn lại nếu grant có thể tạo owner, audit nếu xóa và invalidate cache sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-09 |
| Name | Gỡ vai trò thành viên |
| Description | Organization role manager thu hồi role assignment đúng user, role và organization. Service khóa user/role/org, xóa scoped grant, kiểm tra valid owner còn lại nếu grant có thể tạo owner, audit nếu xóa và invalidate cache sau commit. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/orgs/{orgId}/members/{userId}/roles/{roleId} |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.org; target là member chưa left. |
| Postconditions | Role assignment trong org bị xóa nếu tồn tại. |
| Basic flow | Validate header → xác nhận member → BEGIN → lock user/role/org → DELETE scoped row → owner invariant nếu cần → audit khi deleted → COMMIT → invalidate cache. |
| Alternative flow | Grant không tồn tại: idempotent, không audit. |
| Exception flow | 400 header sai; 403 thiếu permission; 404 membership not found; 409 last-owner invariant. |
| Business rules | Chỉ xóa assignment có org_id bằng route; global role không bị ảnh hưởng. |
| Non-functional requirements | Delete, owner check và audit atomic. |

## 3. Sequence diagram

![UC06-09 — Gỡ vai trò thành viên](../diagrams/sequence/by-usecase/seq-UC06-09.png)

File chỉnh sửa: [seq-UC06-09.drawio](../diagrams/sequence/by-usecase/seq-UC06-09.drawio).

## 4. Bảng dữ liệu liên quan

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| email | text NULL | Email tài khoản |
| display_name | text NULL | Tên hiển thị |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các cột khác không được truy vấn trong use case này |

### public.roles

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| name | text | NOT NULL, UNIQUE |
| scope | text | NOT NULL, DEFAULT global; CHECK global/organization |
| is_system | boolean | NOT NULL, DEFAULT false |
| permission_version, row_version | integer | NOT NULL, DEFAULT 1 |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

### public.organizations

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| legal_name | text | NOT NULL |
| display_name | text | NOT NULL |
| status | text | NOT NULL, DEFAULT active |
| version | integer | NOT NULL, DEFAULT 1 |
| slug | text NULL | UNIQUE partial index khi khác NULL |
| created_at, updated_at | timestamptz | NOT NULL |

### public.organization_members

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| org_id | uuid | NOT NULL; FK organizations(id) ON DELETE CASCADE |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| status | text | NOT NULL, DEFAULT active; CHECK active/suspended/left |
| joined_at, updated_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (org_id, user_id) | — | UNIQUE |

### public.user_roles

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| role_id | uuid | NOT NULL; FK roles(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL là global |
| assigned_by | uuid NULL | Actor cấp quyền |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (user_id, role_id, org_id) | — | Partial UNIQUE index cho global và organization scope |

### public.audit_logs

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| actor_user_id | uuid NULL | FK users(id) ON DELETE SET NULL |
| action | text | NOT NULL |
| target_type | text NULL | Loại đối tượng |
| target_id | uuid NULL | ID đối tượng |
| metadata_json | jsonb NULL | Metadata |
| ip_address, user_agent | text NULL | Thông tin request |
| created_at | timestamptz | NOT NULL; index theo actor/thời gian |

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both; CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

### public.role_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK ghép; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

## 5. Mapping hành động người dùng và database

### 5.1 Gỡ vai trò thành viên → DELETE /api/v1/orgs/{orgId}/members/{userId}/roles/{roleId}

- Handler: AdminOrgsController.RemoveMemberRole → PostgresUserRoleService.RemoveAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: orgId, userId, roleId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<{ orgId, userId, roleId, removed: true }>.
- Lỗi: 400; 403; 404 Membership not found; 409 OrganizationOwnerInvariantViolation.
- Đọc: public.users, public.roles, public.organizations, public.organization_members, public.permissions, public.role_permissions; ghi: public.user_roles, public.audit_logs.

~~~sql
BEGIN;
-- Lock user, role and organization; verify org member context.
DELETE FROM user_roles
WHERE user_id = @user_id AND role_id = @role_id AND org_id = @org_id;
-- If deleted owner-contributing grant, verify another active valid owner remains.
-- Write role.remove audit only if a row was deleted.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao locks, delete, owner invariant và audit. Vi phạm rollback; cache invalidation sau commit.
