# UC06-13 — Xem danh mục vai trò tổ chức

## 1. Tóm tắt chức năng

Organization role manager đọc catalog role có scope organization để chọn khi gán cho member. orgId dùng cho authorization và header consistency; query trả toàn bộ organization-scope roles, không lọc role theo org cụ thể.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-13 |
| Name | Xem danh mục vai trò tổ chức |
| Description | Organization role manager đọc catalog role có scope organization để chọn khi gán cho member. orgId dùng cho authorization và header consistency; query trả toàn bộ organization-scope roles, không lọc role theo org cụ thể. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/orgs/{orgId}/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.org tại org; header nếu có khớp route. |
| Postconditions | Trả organization-scope RoleDto list; database không đổi. |
| Basic flow | Authorize → validate header → SELECT roles WHERE scope=organization ORDER BY name → 200. |
| Alternative flow | Catalog rỗng trả list rỗng. |
| Exception flow | 400 header sai; 403; 401; database error. |
| Business rules | Endpoint chỉ trả role scope organization; kết quả là catalog dùng chung. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-13 — Xem danh mục vai trò tổ chức](../diagrams/sequence/by-usecase/seq-UC06-13.png)

File chỉnh sửa: [seq-UC06-13.drawio](../diagrams/sequence/by-usecase/seq-UC06-13.drawio).

## 4. Bảng dữ liệu liên quan

### public.roles

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| name | text | NOT NULL, UNIQUE |
| scope | text | NOT NULL, DEFAULT global; CHECK global/organization |
| is_system | boolean | NOT NULL, DEFAULT false |
| permission_version, row_version | integer | NOT NULL, DEFAULT 1 |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

## 5. Mapping hành động người dùng và database

### 5.1 Xem danh mục vai trò tổ chức → GET /api/v1/orgs/{orgId}/roles

- Handler: OrganizationReferencesController.Roles → IRoleService.ListAsync("organization").
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: orgId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<RoleDto[]>.
- Lỗi: 400 ValidationError; 401/403; database error.
- Đọc: public.roles; không ghi.

~~~sql
SELECT id, name, description, scope, is_system,
       permission_version, row_version, created_at, updated_at
FROM roles
WHERE scope = 'organization'
ORDER BY name;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
