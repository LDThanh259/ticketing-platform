# UC04-13 — Xem quyền trực tiếp của người dùng

## 1. Tóm tắt chức năng

Quản trị viên xem direct permission overrides global của user. Service join user_permissions với permissions và lọc org_id IS NOT DISTINCT FROM NULL; không đọc quyền kế thừa từ role và không ghi dữ liệu.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-13 |
| Name | Xem quyền trực tiếp của người dùng |
| Description | Quản trị viên xem direct permission overrides global của user. Service join user_permissions với permissions và lọc org_id IS NOT DISTINCT FROM NULL; không đọc quyền kế thừa từ role và không ghi dữ liệu. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/users/{userId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.permissions.manage.global. |
| Postconditions | Trả các direct global overrides; database không đổi. |
| Basic flow | SELECT user_permissions join permissions, lọc user và global scope, sắp theo key → 200. |
| Alternative flow | Không có override thì trả list rỗng. |
| Exception flow | 401/403; database error. |
| Business rules | Response chỉ gồm direct grant/deny, không phải quyền hiệu lực tổng hợp. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC04-13 — Xem quyền trực tiếp của người dùng](../diagrams/sequence/by-usecase/seq-UC04-13.png)

File chỉnh sửa: [seq-UC04-13.drawio](../diagrams/sequence/by-usecase/seq-UC04-13.drawio).

## 4. Bảng dữ liệu liên quan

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

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both, CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

Quan hệ:  user_permissions nối users với permissions và lưu effect.

## 5. Mapping hành động người dùng và database

### 5.1 Xem quyền trực tiếp của người dùng → GET /api/v1/identity/users/{userId}/permissions

- Handler: AdminRolesController.GetUserPermissions → IUserPermissionService.ListAtScopeAsync.
- Access: RequirePermission + PrivilegedMfa; identity.permissions.manage.global.
- Request: userId trong route.
- Response: 200 ApiResponse<IReadOnlyList<UserPermissionAssignment>>.
- Lỗi: 401/403; database error.
- Đọc: public.user_permissions, public.permissions; không ghi.

~~~sql
SELECT up.user_id, up.permission_id, up.org_id, p.key, up.effect, up.assigned_by, up.assigned_at
FROM user_permissions up
JOIN permissions p ON p.id = up.permission_id
WHERE up.user_id = @user_id AND up.org_id IS NOT DISTINCT FROM NULL
ORDER BY p.key;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi hoặc rollback.
