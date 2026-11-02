# UC04-07 — Xem quyền của vai trò

## 1. Tóm tắt chức năng

Quản trị viên đọc permission keys thuộc một role cùng permission_version hiện tại. Service kiểm tra role tồn tại rồi join role_permissions với permissions và sắp theo key; chỉ đọc database.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-07 |
| Name | Xem quyền của vai trò |
| Description | Quản trị viên đọc permission keys thuộc một role cùng permission_version hiện tại. Service kiểm tra role tồn tại rồi join role_permissions với permissions và sắp theo key; chỉ đọc database. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/roles/{roleId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Trả danh sách key; database không đổi. |
| Basic flow | Đọc permission_version của role → đọc permission keys qua join → trả 200. |
| Alternative flow | Role không có permission thì trả list rỗng. |
| Exception flow | 404 nếu role không tồn tại; 401/403. |
| Business rules | Response endpoint chỉ là danh sách key; snapshot service cũng lấy version để hỗ trợ cache. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC04-07 — Xem quyền của vai trò](../diagrams/sequence/by-usecase/seq-UC04-07.png)

File chỉnh sửa: [seq-UC04-07.drawio](../diagrams/sequence/by-usecase/seq-UC04-07.drawio).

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

### public.role_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK một phần; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép với role_id; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both, CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

Quan hệ: role_permissions nối roles với permissions.

## 5. Mapping hành động người dùng và database

### 5.1 Xem quyền của vai trò → GET /api/v1/identity/roles/{roleId}/permissions

- Handler: AdminRolesController.GetRolePermissions → IRoleService.GetPermissionSnapshotAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: roleId trong route.
- Response: 200 ApiResponse<IReadOnlyList<string>>.
- Lỗi: 404 NotFound; 401/403; database error.
- Đọc: public.roles, public.role_permissions, public.permissions; không ghi.

~~~sql
SELECT permission_version FROM roles WHERE id = @role_id LIMIT 1;
SELECT p.key
FROM role_permissions rp
JOIN permissions p ON p.id = rp.permission_id
WHERE rp.role_id = @role_id
ORDER BY p.key;
~~~

- Transaction/lock/rollback: Hai SELECT riêng, không transaction ghi hoặc lock. Không có DML để rollback.
