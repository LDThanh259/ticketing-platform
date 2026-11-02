# UC04-15 — Gỡ quyền trực tiếp của người dùng

## 1. Tóm tắt chức năng

Quản trị viên thu hồi direct permission global của user. Service khóa user, kiểm tra scope, khóa assignment nếu có, xóa đúng scope và ghi audit khi có row; cache invalidate sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-15 |
| Name | Gỡ quyền trực tiếp của người dùng |
| Description | Quản trị viên thu hồi direct permission global của user. Service khóa user, kiểm tra scope, khóa assignment nếu có, xóa đúng scope và ghi audit khi có row; cache invalidate sau commit. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/identity/users/{userId}/permissions/{permissionId} |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.permissions.manage.global. |
| Postconditions | Direct global override bị xóa nếu tồn tại. |
| Basic flow | BEGIN → lock user → validate permission scope → đọc assignment FOR UPDATE → DELETE → kiểm tra owner invariant nếu có → audit khi đã xóa → COMMIT → invalidate cache. |
| Alternative flow | Assignment không tồn tại: không ghi audit. |
| Exception flow | 404 nếu user/permission không tồn tại hoặc scope không hợp lệ; 409 nếu vi phạm owner invariant; 401/403. |
| Business rules | Chỉ xóa org_id NULL; assignment theo organization không bị ảnh hưởng. |
| Non-functional requirements | Delete, invariant check và audit atomic; cache invalidation sau commit. |

## 3. Sequence diagram

![UC04-15 — Gỡ quyền trực tiếp của người dùng](../diagrams/sequence/by-usecase/seq-UC04-15.png)

File chỉnh sửa: [seq-UC04-15.drawio](../diagrams/sequence/by-usecase/seq-UC04-15.drawio).

## 4. Bảng dữ liệu liên quan

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các trường khác không được truy vấn trong use case này |

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both, CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

### public.user_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| permission_id | uuid | NOT NULL; FK permissions(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL biểu thị global |
| effect | text | NOT NULL, DEFAULT allow, CHECK allow/deny |
| assigned_by | uuid NULL | Actor cấp quyền |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (user_id, permission_id, org_id) | — | Partial UNIQUE index tách global và organization scope |



Quan hệ:  user_permissions nối users với permissions và lưu effect.

## 5. Mapping hành động người dùng và database

### 5.1 Gỡ quyền trực tiếp của người dùng → DELETE /api/v1/identity/users/{userId}/permissions/{permissionId}

- Handler: AdminRolesController.RemoveUserPermission → PostgresUserPermissionService.RemoveAsync.
- Access: RequirePermission + PrivilegedMfa; identity.permissions.manage.global.
- Request: userId và permissionId trong route.
- Response: 200 ApiResponse<{ userId, permissionId, removed: true }>.
- Lỗi: 404 NotFound; 409 OrganizationOwnerInvariantViolation; 401/403.
- Đọc: public.users, public.permissions; ghi: public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Service khóa user; đọc override theo user/permission/global scope FOR UPDATE.
DELETE FROM user_permissions
WHERE user_id = @user_id AND permission_id = @permission_id AND org_id IS NULL;
-- Nếu xóa row: kiểm tra owner invariant liên quan và ghi audit_logs.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao lock, delete, invariant check và audit. Vi phạm hoặc lỗi trước commit rollback; cache invalidation sau commit.
