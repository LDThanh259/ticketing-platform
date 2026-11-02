# UC04-09 — Gỡ quyền khỏi vai trò

## 1. Tóm tắt chức năng

Quản trị viên gỡ một permission khỏi role thường. Service kiểm tra role/permission trong transaction, xóa liên kết và cập nhật permission_version khi có row bị xóa; thay đổi có thể bị từ chối nếu loại bỏ quyền owner làm organization mất owner hợp lệ.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-09 |
| Name | Gỡ quyền khỏi vai trò |
| Description | Quản trị viên gỡ một permission khỏi role thường. Service kiểm tra role/permission trong transaction, xóa liên kết và cập nhật permission_version khi có row bị xóa; thay đổi có thể bị từ chối nếu loại bỏ quyền owner làm organization mất owner hợp lệ. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/identity/roles/{roleId}/permissions/{permissionId} |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Liên kết role-permission bị xóa nếu tồn tại. |
| Basic flow | BEGIN → kiểm tra role mutable → DELETE liên kết → kiểm tra owner invariant nếu liên quan → tăng permission_version khi xóa → COMMIT. |
| Alternative flow | Liên kết không tồn tại: thao tác idempotent, không tăng version. |
| Exception flow | 404 nếu role/permission không tồn tại; 409 nếu system role hoặc vi phạm owner invariant. |
| Business rules | Không được làm organization mất owner hợp lệ. |
| Non-functional requirements | Xóa, owner guard và version bump nằm trong cùng transaction. |

## 3. Sequence diagram

![UC04-09 — Gỡ quyền khỏi vai trò](../diagrams/sequence/by-usecase/seq-UC04-09.png)

File chỉnh sửa: [seq-UC04-09.drawio](../diagrams/sequence/by-usecase/seq-UC04-09.drawio).

## 4. Bảng dữ liệu liên quan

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

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both, CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

### public.role_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK một phần; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép với role_id; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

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





Quan hệ: role_permissions nối roles với permissions. user_roles nối users với roles và organization scope.

## 5. Mapping hành động người dùng và database

### 5.1 Gỡ quyền khỏi vai trò → DELETE /api/v1/identity/roles/{roleId}/permissions/{permissionId}

- Handler: AdminRolesController.RemoveRolePermission → PostgresRoleService.RemovePermissionAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: roleId và permissionId trong route.
- Response: 200 ApiResponse<{ roleId, permissionId, removed: true }>.
- Lỗi: 404 NotFound; 409 SystemRoleReadOnly/OrganizationOwnerInvariantViolation; 401/403.
- Đọc: public.roles, public.permissions, public.user_roles, public.organization_members, public.organizations; ghi: public.role_permissions và permission_version trong public.roles.

~~~sql
BEGIN;
-- Service khóa/kiểm tra role và permission.
DELETE FROM role_permissions WHERE role_id = @role_id AND permission_id = @permission_id;
-- Nếu xóa thành công: kiểm tra owner invariant khi permission là quyền quản lý owner.
UPDATE roles SET permission_version = permission_version + 1, updated_at = now()
WHERE id = @role_id;
COMMIT;
~~~

- Transaction/lock/rollback: BEGIN bao kiểm tra, DELETE, owner guard và version bump. Vi phạm invariant hoặc lỗi giữa luồng rollback transaction.
