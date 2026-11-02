# UC04-12 — Gỡ vai trò của người dùng

## 1. Tóm tắt chức năng

Quản trị viên thu hồi role global của user. Service khóa user/role, xóa assignment tại org_id NULL và ghi audit nếu có row bị xóa; sau commit invalidates cache. Không xóa role catalog.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-12 |
| Name | Gỡ vai trò của người dùng |
| Description | Quản trị viên thu hồi role global của user. Service khóa user/role, xóa assignment tại org_id NULL và ghi audit nếu có row bị xóa; sau commit invalidates cache. Không xóa role catalog. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/identity/users/{userId}/roles/{roleId} |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Global grant bị thu hồi nếu tồn tại. |
| Basic flow | BEGIN → lock user và role → DELETE theo user/role và org_id NULL → audit nếu đã xóa → COMMIT → invalidate cache. |
| Alternative flow | Không có grant: idempotent, không ghi audit. |
| Exception flow | 404 nếu user/role không tồn tại; 401/403; owner invariant áp dụng cho org scope, không phải global endpoint. |
| Business rules | DELETE chỉ nhắm global assignment, không ảnh hưởng grant theo organization. |
| Non-functional requirements | Delete và audit atomic; cache invalidation sau commit. |

## 3. Sequence diagram

![UC04-12 — Gỡ vai trò của người dùng](../diagrams/sequence/by-usecase/seq-UC04-12.png)

File chỉnh sửa: [seq-UC04-12.drawio](../diagrams/sequence/by-usecase/seq-UC04-12.drawio).

## 4. Bảng dữ liệu liên quan

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các trường khác không được truy vấn trong use case này |

### public.roles

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| name | text | Tên role; NOT NULL, UNIQUE |
| description | text NULL | Mô tả |
| scope | text | NOT NULL, DEFAULT global, CHECK global/organization |
| is_system | boolean | NOT NULL, DEFAULT false |
| permission_version | integer | NOT NULL, DEFAULT 1 |
| row_version | integer | NOT NULL, DEFAULT 1 |
| created_at, updated_at | timestamptz | NOT NULL |

### public.user_roles

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| role_id | uuid | NOT NULL; FK roles(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL biểu thị global |
| assigned_by | uuid NULL | Actor cấp quyền |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (user_id, role_id, org_id) | — | Partial UNIQUE index tách global và organization scope |



Quan hệ:  user_roles nối users với roles và organization scope.

## 5. Mapping hành động người dùng và database

### 5.1 Gỡ vai trò của người dùng → DELETE /api/v1/identity/users/{userId}/roles/{roleId}

- Handler: AdminRolesController.RemoveUserRole → PostgresUserRoleService.RemoveAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: userId và roleId trong route.
- Response: 200 ApiResponse<{ userId, roleId, removed: true }>.
- Lỗi: 404 NotFound; 401/403; database conflict/error.
- Đọc: public.users, public.roles; ghi: public.user_roles, public.audit_logs.

~~~sql
BEGIN;
-- Service khóa user và role.
DELETE FROM user_roles
WHERE user_id = @user_id AND role_id = @role_id AND org_id IS NULL;
-- Nếu xóa row: ghi audit_logs trong transaction.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao lock, DELETE và audit. Lỗi trước COMMIT rollback; cache invalidate sau commit.
