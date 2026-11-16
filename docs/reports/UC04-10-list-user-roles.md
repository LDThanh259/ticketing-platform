# UC04-10 — Xem vai trò của người dùng

## 1. Tóm tắt chức năng

Quản trị viên xem các role grant global của một user. Service đọc user_roles join roles; controller chỉ trả các assignment có org_id NULL. Không sửa database.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-10 |
| Name | Xem vai trò của người dùng |
| Description | Quản trị viên xem các role grant global của một user. Service đọc user_roles join roles; controller chỉ trả các assignment có org_id NULL. Không sửa database. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/users/{userId}/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Trả danh sách global role assignments; database không đổi. |
| Basic flow | SELECT assignments join roles theo user → lọc orgId null trong controller → trả 200. |
| Alternative flow | Không có assignment global thì trả list rỗng. |
| Exception flow | 401/403; truy vấn không đòi user phải có assignment. |
| Business rules | Endpoint global không trả role theo organization. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC04-10 — Xem vai trò của người dùng](../diagrams/sequence/by-usecase/seq-UC04-10.png)

File chỉnh sửa: [seq-UC04-10.drawio](../diagrams/sequence/by-usecase/seq-UC04-10.drawio).

## 4. Bảng dữ liệu liên quan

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

Quan hệ:  user_roles nối users với roles và organization scope.

## 5. Mapping hành động người dùng và database

### 5.1 Xem vai trò của người dùng → GET /api/v1/identity/users/{userId}/roles

- Handler: AdminRolesController.GetUserRoles → IUserRoleService.ListForUserAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: userId trong route.
- Response: 200 ApiResponse<IReadOnlyList<UserRoleAssignment>>; gồm user/role/org, tên/scope/version role, actor và thời điểm cấp.
- Lỗi: 401/403; database error.
- Đọc: public.user_roles, public.roles; không ghi.

~~~sql
SELECT ur.user_id, ur.role_id, ur.org_id, r.name, r.scope, r.permission_version, ur.assigned_by, ur.assigned_at
FROM user_roles ur
JOIN roles r ON r.id = ur.role_id
WHERE ur.user_id = @user_id
ORDER BY r.name;
-- Controller chỉ giữ các kết quả có org_id IS NULL.
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
