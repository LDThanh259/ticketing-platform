# UC04-06 — Tạo quyền

## 1. Tóm tắt chức năng

Quản trị viên thêm permission key vào catalog với module, scope và description tùy chọn. Service trim key/module, kiểm tra scope và INSERT; UNIQUE key xử lý trùng mà không tạo bản ghi.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-06 |
| Name | Tạo quyền |
| Description | Quản trị viên thêm permission key vào catalog với module, scope và description tùy chọn. Service trim key/module, kiểm tra scope và INSERT; UNIQUE key xử lý trùng mà không tạo bản ghi. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.permissions.manage.global. |
| Postconditions | Permission catalog entry mới được lưu và trả PermissionDto. |
| Basic flow | Validate key/module/scope → INSERT permissions → trả bản ghi RETURNING. |
| Alternative flow | Không có alternative flow. |
| Exception flow | 400 nếu key/module rỗng hoặc scope ngoài global/organization/both; 409 nếu trùng key. |
| Business rules | Key và module được trim; scope mặc định both. |
| Non-functional requirements | UNIQUE key là ràng buộc cuối cùng chống trùng. |

## 3. Sequence diagram

![UC04-06 — Tạo quyền](../diagrams/sequence/by-usecase/seq-UC04-06.png)

File chỉnh sửa: [seq-UC04-06.drawio](../diagrams/sequence/by-usecase/seq-UC04-06.drawio).

## 4. Bảng dữ liệu liên quan

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both, CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

Quan hệ:

## 5. Mapping hành động người dùng và database

### 5.1 Tạo quyền → POST /api/v1/identity/permissions

- Handler: AdminRolesController.CreatePermission → PostgresPermissionService.CreateAsync.
- Access: RequirePermission + PrivilegedMfa; identity.permissions.manage.global.
- Request: { key, module, scope? = both, description? }.
- Response: 200 ApiResponse<PermissionDto>.
- Lỗi: 400 validation; 409 Conflict nếu key tồn tại; 401/403.
- Đọc/ghi: public.permissions; INSERT tạo catalog entry và RETURNING DTO.

~~~sql
INSERT INTO permissions (id, key, module, scope, description, created_at, updated_at)
VALUES (@id, @key, @module, @scope, @description, now(), now())
ON CONFLICT (key) DO NOTHING
RETURNING id, key, module, scope, description, created_at, updated_at;
~~~

- Transaction/lock/rollback: Một INSERT statement; không có explicit transaction riêng. UNIQUE conflict không ghi và service trả conflict.
