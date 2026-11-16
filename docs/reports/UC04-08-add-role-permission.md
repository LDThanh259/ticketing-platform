# UC04-08 — Gán quyền cho vai trò

## 1. Tóm tắt chức năng

Quản trị viên thêm permission vào role thường. Service mở transaction, khóa/kiểm tra role và permission, INSERT liên kết nếu chưa có; chỉ khi có insert mới tăng permission_version để cache nhận biết thay đổi.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-08 |
| Name | Gán quyền cho vai trò |
| Description | Quản trị viên thêm permission vào role thường. Service mở transaction, khóa/kiểm tra role và permission, INSERT liên kết nếu chưa có; chỉ khi có insert mới tăng permission_version để cache nhận biết thay đổi. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/roles/{roleId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.global, role và permission tồn tại. |
| Postconditions | Liên kết role-permission tồn tại; permission_version tăng nếu liên kết mới. |
| Basic flow | BEGIN → kiểm tra role mutable và permission → INSERT ON CONFLICT DO NOTHING → nếu insert thì tăng version → COMMIT. |
| Alternative flow | Liên kết đã tồn tại: trả thành công, không tăng version. |
| Exception flow | 404 nếu thiếu role/permission; 409 nếu system role. |
| Business rules | Role hệ thống chỉ được quản lý bởi seed catalog. |
| Non-functional requirements | Mutation và tăng version atomic trong transaction. |

## 3. Sequence diagram

![UC04-08 — Gán quyền cho vai trò](../diagrams/sequence/by-usecase/seq-UC04-08.png)

File chỉnh sửa: [seq-UC04-08.drawio](../diagrams/sequence/by-usecase/seq-UC04-08.drawio).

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

Quan hệ: role_permissions nối roles với permissions.

## 5. Mapping hành động người dùng và database

### 5.1 Gán quyền cho vai trò → POST /api/v1/identity/roles/{roleId}/permissions

- Handler: AdminRolesController.AddRolePermission → PostgresRoleService.AddPermissionAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: { permissionId }.
- Response: 200 ApiResponse<{ roleId, permissionId, added: true }>.
- Lỗi: 404 NotFound; 409 SystemRoleReadOnly; 401/403.
- Đọc: public.roles, public.permissions; ghi: public.role_permissions và permission_version trong public.roles.

~~~sql
BEGIN;
-- Service kiểm tra role mutable và permission tồn tại trong transaction.
INSERT INTO role_permissions (role_id, permission_id, created_at)
VALUES (@role_id, @permission_id, now())
ON CONFLICT (role_id, permission_id) DO NOTHING;
-- Chỉ khi INSERT thực sự tạo row:
UPDATE roles SET permission_version = permission_version + 1, updated_at = now()
WHERE id = @role_id;
COMMIT;
~~~

- Transaction/lock/rollback: BEGIN bao kiểm tra, insert và version bump. Exception trước COMMIT rollback cả liên kết lẫn version.
