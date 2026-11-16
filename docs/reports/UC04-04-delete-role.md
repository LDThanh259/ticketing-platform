# UC04-04 — Xóa vai trò

## 1. Tóm tắt chức năng

Quản trị viên xóa role không phải system role và chưa được gán cho user. Service khóa bản ghi role trong transaction, kiểm tra user_roles rồi DELETE; FK cascade xóa liên kết role_permissions.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-04 |
| Name | Xóa vai trò |
| Description | Quản trị viên xóa role không phải system role và chưa được gán cho user. Service khóa bản ghi role trong transaction, kiểm tra user_roles rồi DELETE; FK cascade xóa liên kết role_permissions. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/identity/roles/{id} |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Role bị xóa; role_permissions liên quan bị cascade xóa. |
| Basic flow | BEGIN → SELECT role FOR UPDATE → chặn system role → kiểm tra user_roles → DELETE → COMMIT. |
| Alternative flow | Không có assignment: tiếp tục xóa. |
| Exception flow | 404 nếu role không tồn tại; 409 nếu system role hoặc đang được gán. |
| Business rules | Role đã gán cho bất kỳ user nào không được xóa. |
| Non-functional requirements | Kiểm tra và xóa nằm cùng transaction để tránh race. |

## 3. Sequence diagram

![UC04-04 — Xóa vai trò](../diagrams/sequence/by-usecase/seq-UC04-04.png)

File chỉnh sửa: [seq-UC04-04.drawio](../diagrams/sequence/by-usecase/seq-UC04-04.drawio).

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

### public.role_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK một phần; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép với role_id; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

Quan hệ: role_permissions nối roles với permissions. user_roles nối users với roles và organization scope.

## 5. Mapping hành động người dùng và database

### 5.1 Xóa vai trò → DELETE /api/v1/identity/roles/{id}

- Handler: AdminRolesController.DeleteRole → PostgresRoleService.DeleteAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: ID trong route; không body.
- Response: 200 ApiResponse<{ deleted: true }>.
- Lỗi: 404 NotFound; 409 SystemRoleReadOnly/Conflict; 401/403.
- Đọc: public.roles, public.user_roles; ghi: DELETE public.roles, FK cascade xóa public.role_permissions.

~~~sql
BEGIN;
SELECT is_system FROM roles WHERE id = @id FOR UPDATE;
SELECT 1 FROM user_roles WHERE role_id = @id LIMIT 1;
DELETE FROM roles WHERE id = @id;
COMMIT;
~~~

- Transaction/lock/rollback: BEGIN bao lock, kiểm tra assignment và DELETE. FK role_permissions ON DELETE CASCADE; exception trước COMMIT làm rollback transaction.
