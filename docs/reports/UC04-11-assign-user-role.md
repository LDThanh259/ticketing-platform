# UC04-11 — Gán vai trò cho người dùng

## 1. Tóm tắt chức năng

Quản trị viên cấp role global cho user. Endpoint từ chối orgId trong body; service kiểm tra user và scope role, khóa các bản ghi cần thiết, thêm grant và audit trong một transaction, rồi invalidates permission cache.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-11 |
| Name | Gán vai trò cho người dùng |
| Description | Quản trị viên cấp role global cho user. Endpoint từ chối orgId trong body; service kiểm tra user và scope role, khóa các bản ghi cần thiết, thêm grant và audit trong một transaction, rồi invalidates permission cache. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{userId}/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.global; user và role tồn tại. |
| Postconditions | Global user_roles assignment được tạo; audit được ghi nếu assignment mới. |
| Basic flow | Từ chối orgId khác null → BEGIN → lock user/role, validate scope → INSERT grant → audit → COMMIT → invalidate cache. |
| Alternative flow | Grant đã tồn tại: không tạo bản ghi trùng theo unique scope. |
| Exception flow | 400 nếu body có orgId; 404 nếu thiếu user/role; conflict/validation nếu scope không khớp. |
| Business rules | Global grant lưu org_id NULL; role scope phải phù hợp global. |
| Non-functional requirements | Grant và audit atomic; cache invalidate sau commit. |

## 3. Sequence diagram

![UC04-11 — Gán vai trò cho người dùng](../diagrams/sequence/by-usecase/seq-UC04-11.png)

File chỉnh sửa: [seq-UC04-11.drawio](../diagrams/sequence/by-usecase/seq-UC04-11.drawio).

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

### 5.1 Gán vai trò cho người dùng → POST /api/v1/identity/users/{userId}/roles

- Handler: AdminRolesController.AssignUserRole → PostgresUserRoleService.AssignAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: { roleId, orgId? }; orgId phải null hoặc bỏ.
- Response: 200 ApiResponse<{ userId, roleId, assigned: true }>.
- Lỗi: 400 ValidationError khi orgId được gửi; 404 NotFound; 409 khi scope/invariant không hợp lệ; 401/403.
- Đọc: public.users, public.roles; ghi: public.user_roles, public.audit_logs.

~~~sql
BEGIN;
-- Service khóa user và role, sau đó xác nhận role phù hợp global scope.
INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
VALUES (@id, @user_id, @role_id, NULL, @actor_id, now(), 1);
-- Nếu bản ghi được thêm: ghi audit_logs trong cùng transaction.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao validation, insert và audit; lỗi trước commit rollback. Permission cache invalidation chạy sau commit.
