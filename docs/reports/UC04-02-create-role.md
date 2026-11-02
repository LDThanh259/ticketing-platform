# UC04-02 — Tạo vai trò

## 1. Tóm tắt chức năng

Quản trị viên tạo role ứng dụng với name, description và scope global hoặc organization. PostgreSQL INSERT gán ID và các version mặc định; UNIQUE name ngăn trùng. Không tạo role hệ thống qua API.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-02 |
| Name | Tạo vai trò |
| Description | Quản trị viên tạo role ứng dụng với name, description và scope global hoặc organization. PostgreSQL INSERT gán ID và các version mặc định; UNIQUE name ngăn trùng. Không tạo role hệ thống qua API. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.global. |
| Postconditions | Role mới được lưu và trả RoleDto. |
| Basic flow | Validate name/scope/isSystem → INSERT role → trả bản ghi RETURNING. |
| Alternative flow | Không có alternative flow. |
| Exception flow | 400 khi name/scope không hợp lệ hoặc yêu cầu system role; 409 khi trùng name. |
| Business rules | Name được trim; scope chỉ global/organization; isSystem=true bị từ chối và DB lưu false. |
| Non-functional requirements | Trùng tên được phát hiện bằng UNIQUE, không phụ thuộc pre-check. |

## 3. Sequence diagram

![UC04-02 — Tạo vai trò](../diagrams/sequence/by-usecase/seq-UC04-02.png)

File chỉnh sửa: [seq-UC04-02.drawio](../diagrams/sequence/by-usecase/seq-UC04-02.drawio).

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

### 5.1 Tạo vai trò → POST /api/v1/identity/roles

- Handler: AdminRolesController.CreateRole → PostgresRoleService.CreateAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.global.
- Request: { name, description?, scope? = global, isSystem? = false }.
- Response: 200 ApiResponse<RoleDto> với role vừa tạo.
- Lỗi: 400 validation; 409 Conflict nếu name đã tồn tại; 401/403.
- Đọc/ghi: public.roles; INSERT tạo role và RETURNING trả DTO.

~~~sql
INSERT INTO roles (id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at)
VALUES (@id, @name, @description, @scope, FALSE, 1, 1, now(), now())
ON CONFLICT (name) DO NOTHING
RETURNING id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at;
~~~

- Transaction/lock/rollback: Một INSERT statement; không có application transaction riêng. Nếu UNIQUE conflict thì không ghi và service trả conflict.
