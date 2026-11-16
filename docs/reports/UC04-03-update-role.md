# UC04-03 — Cập nhật vai trò

## 1. Tóm tắt chức năng

Quản trị viên đổi name hoặc description của role thường. Service kiểm tra role tồn tại, cấm sửa role hệ thống và dùng expectedRowVersion để phát hiện ghi đồng thời; UPDATE tăng row_version và updated_at.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-03 |
| Name | Cập nhật vai trò |
| Description | Quản trị viên đổi name hoặc description của role thường. Service kiểm tra role tồn tại, cấm sửa role hệ thống và dùng expectedRowVersion để phát hiện ghi đồng thời; UPDATE tăng row_version và updated_at. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | PUT /api/v1/identity/roles/{id} |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.global và có role ID hợp lệ. |
| Postconditions | Role được cập nhật và trả RoleDto mới. |
| Basic flow | Đọc role hiện tại → validate system role và expectedRowVersion → UPDATE có điều kiện version → trả row. |
| Alternative flow | Không có alternative flow. |
| Exception flow | 404 nếu role không tồn tại; 409 nếu system role hoặc row version cũ. |
| Business rules | Name bắt buộc sau trim; name trùng bị từ chối bởi UNIQUE; row_version tăng 1. |
| Non-functional requirements | Optimistic concurrency; không ghi nếu version khác. |

## 3. Sequence diagram

![UC04-03 — Cập nhật vai trò](../diagrams/sequence/by-usecase/seq-UC04-03.png)

File chỉnh sửa: [seq-UC04-03.drawio](../diagrams/sequence/by-usecase/seq-UC04-03.drawio).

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

### 5.1 Cập nhật vai trò → PUT /api/v1/identity/roles/{id}

- Handler: AdminRolesController.UpdateRole → PostgresRoleService.UpdateAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: { name, description?, expectedRowVersion }.
- Response: 200 ApiResponse<RoleDto>.
- Lỗi: 400 validation; 404 NotFound; 409 SystemRoleReadOnly/Conflict; 401/403.
- Đọc/ghi: public.roles; UPDATE theo id và row_version, RETURNING DTO.

~~~sql
UPDATE roles
SET name = @name, description = @description,
    row_version = row_version + 1, updated_at = now()
WHERE id = @id AND row_version = @expected_row_version
RETURNING id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at;
~~~

- Transaction/lock/rollback: Service uses conditional UPDATE; zero returned rows are resolved as missing role or stale version. No separate explicit transaction is declared for this statement.
