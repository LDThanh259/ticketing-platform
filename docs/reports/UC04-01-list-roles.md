# UC04-01 — Xem danh sách vai trò

## 1. Tóm tắt chức năng

Quản trị viên có quyền RBAC đọc danh mục role, có thể lọc theo scope. Service chỉ truy vấn public.roles và sắp theo name; không thay đổi dữ liệu, không mở transaction ghi hay lock.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-01 |
| Name | Xem danh sách vai trò |
| Description | Quản trị viên có quyền RBAC đọc danh mục role, có thể lọc theo scope. Service chỉ truy vấn public.roles và sắp theo name; không thay đổi dữ liệu, không mở transaction ghi hay lock. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Trả danh sách RoleDto; database không đổi. |
| Basic flow | Authorize → đọc scope tùy chọn → SELECT roles → sắp theo name → trả 200. |
| Alternative flow | Không có role phù hợp thì trả danh sách rỗng. |
| Exception flow | 401/403 nếu không đạt authentication/permission; lỗi database theo error handler chung. |
| Business rules | Nếu query scope có giá trị thì chỉ trả role có scope đó. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC04-01 — Xem danh sách vai trò](../diagrams/sequence/by-usecase/seq-UC04-01.png)

File chỉnh sửa: [seq-UC04-01.drawio](../diagrams/sequence/by-usecase/seq-UC04-01.drawio).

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

Quan hệ:

## 5. Mapping hành động người dùng và database

### 5.1 Xem danh sách vai trò → GET /api/v1/identity/roles

- Handler: AdminRolesController.ListRoles → IRoleService.ListAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: Query scope tùy chọn (global hoặc organization).
- Response: 200 ApiResponse<IReadOnlyList<RoleDto>> gồm id, name, description, scope, isSystem, permissionVersion, rowVersion và timestamps.
- Lỗi: 401, 403; database error được chuẩn hóa.
- Đọc: public.roles; không ghi.

~~~sql
-- Khi scope không được truyền:
SELECT id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at
FROM roles ORDER BY name;
-- Khi scope được truyền:
SELECT id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at
FROM roles WHERE scope = @scope ORDER BY name;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, row lock hoặc rollback.
