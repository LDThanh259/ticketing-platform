# UC04-14 — Gán quyền trực tiếp cho người dùng

## 1. Tóm tắt chức năng

Quản trị viên cấp direct permission allow/deny ở global scope. Endpoint từ chối orgId, service kiểm tra user, permission và scope, upsert grant trong transaction, ghi audit và invalidate permission cache sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-14 |
| Name | Gán quyền trực tiếp cho người dùng |
| Description | Quản trị viên cấp direct permission allow/deny ở global scope. Endpoint từ chối orgId, service kiểm tra user, permission và scope, upsert grant trong transaction, ghi audit và invalidate permission cache sau commit. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{userId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.permissions.manage.global; user và permission tồn tại. |
| Postconditions | Direct user permission global được thêm hoặc cập nhật effect. |
| Basic flow | Validate orgId null → BEGIN → lock user và validate permission scope/effect → upsert user_permissions → audit → COMMIT → invalidate cache. |
| Alternative flow | Nếu đã có cùng scope thì cập nhật effect thay vì tạo grant trùng. |
| Exception flow | 400 nếu orgId/effect/scope không hợp lệ; 404 nếu thiếu user/permission; 409 nếu owner invariant bị vi phạm. |
| Business rules | Effect chỉ allow hoặc deny; org_id NULL; audit permission.assign được ghi mỗi lần gọi. |
| Non-functional requirements | Upsert và audit atomic; cache invalidation sau commit. |

## 3. Sequence diagram

![UC04-14 — Gán quyền trực tiếp cho người dùng](../diagrams/sequence/by-usecase/seq-UC04-14.png)

File chỉnh sửa: [seq-UC04-14.drawio](../diagrams/sequence/by-usecase/seq-UC04-14.drawio).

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

### 5.1 Gán quyền trực tiếp cho người dùng → POST /api/v1/identity/users/{userId}/permissions

- Handler: AdminRolesController.AssignUserPermission → PostgresUserPermissionService.AssignAsync.
- Access: RequirePermission + PrivilegedMfa; identity.permissions.manage.global.
- Request: { permissionId, orgId? = null, effect? = allow }.
- Response: 200 ApiResponse<{ userId, permissionId, effect, assigned: true }>.
- Lỗi: 400 ValidationError; 404 NotFound; 409 Conflict/owner invariant; 401/403.
- Đọc: public.users, public.permissions; ghi: public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Service khóa user, kiểm tra permission và scope, rồi upsert theo scoped unique key.
INSERT INTO user_permissions (id, user_id, permission_id, org_id, effect, assigned_by, assigned_at, row_version)
VALUES (@id, @user_id, @permission_id, NULL, @effect, @actor_id, now(), 1)
ON CONFLICT (user_id, permission_id) WHERE org_id IS NULL
DO UPDATE SET effect = EXCLUDED.effect, assigned_by = EXCLUDED.assigned_by,
              assigned_at = now(), row_version = user_permissions.row_version + 1;
-- Ghi audit permission.assign trong transaction.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao kiểm tra, upsert và audit. Exception trước COMMIT rollback; cache invalidation sau commit.
