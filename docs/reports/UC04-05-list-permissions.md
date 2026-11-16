# UC04-05 — Xem danh mục quyền

## 1. Tóm tắt chức năng

Quản trị viên xem catalog permission để dùng trong cấu hình role và direct grant. Service SELECT các cột PermissionDto từ public.permissions, sắp theo key; database không thay đổi.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC04-05 |
| Name | Xem danh mục quyền |
| Description | Quản trị viên xem catalog permission để dùng trong cấu hình role và direct grant. Service SELECT các cột PermissionDto từ public.permissions, sắp theo key; database không thay đổi. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.permissions.manage.global. |
| Postconditions | Trả danh sách PermissionDto; database không đổi. |
| Basic flow | Authorize → SELECT permissions ORDER BY key → map DTO → 200. |
| Alternative flow | Catalog rỗng thì trả list rỗng. |
| Exception flow | 401/403; lỗi database theo error handler chung. |
| Business rules | Danh sách gồm key, module, scope, description và timestamps. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC04-05 — Xem danh mục quyền](../diagrams/sequence/by-usecase/seq-UC04-05.png)

File chỉnh sửa: [seq-UC04-05.drawio](../diagrams/sequence/by-usecase/seq-UC04-05.drawio).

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

### 5.1 Xem danh mục quyền → GET /api/v1/identity/permissions

- Handler: AdminRolesController.ListPermissions → PostgresPermissionService.ListAsync.
- Access: RequirePermission + PrivilegedMfa; identity.permissions.manage.global.
- Request: Không body/query.
- Response: 200 ApiResponse<IReadOnlyList<PermissionDto>>.
- Lỗi: 401/403; database error được chuẩn hóa.
- Đọc: public.permissions; không ghi.

~~~sql
SELECT id, key, module, scope, description, created_at, updated_at
FROM permissions
ORDER BY key;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
