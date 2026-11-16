# UC06-14 — Xem danh mục quyền tổ chức

## 1. Tóm tắt chức năng

Organization role manager đọc permission catalog dùng được trong organization. Service đọc permissions, controller giữ scope organization hoặc both; orgId phục vụ authorize và kiểm tra header, không dùng làm filter dữ liệu catalog.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-14 |
| Name | Xem danh mục quyền tổ chức |
| Description | Organization role manager đọc permission catalog dùng được trong organization. Service đọc permissions, controller giữ scope organization hoặc both; orgId phục vụ authorize và kiểm tra header, không dùng làm filter dữ liệu catalog. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/orgs/{orgId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.roles.manage.org tại org; header nếu có khớp route. |
| Postconditions | Trả permission catalog scope organization/both; database không đổi. |
| Basic flow | Authorize → validate header → SELECT permissions ORDER BY key → lọc scope organization/both → 200. |
| Alternative flow | Không có permission phù hợp thì trả list rỗng. |
| Exception flow | 400 header sai; 403; 401; database error. |
| Business rules | Không trả global-only permission. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-14 — Xem danh mục quyền tổ chức](../diagrams/sequence/by-usecase/seq-UC06-14.png)

File chỉnh sửa: [seq-UC06-14.drawio](../diagrams/sequence/by-usecase/seq-UC06-14.drawio).

## 4. Bảng dữ liệu liên quan

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both; CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

## 5. Mapping hành động người dùng và database

### 5.1 Xem danh mục quyền tổ chức → GET /api/v1/orgs/{orgId}/permissions

- Handler: OrganizationReferencesController.Permissions → IPermissionService.ListAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: orgId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<PermissionDto[]>.
- Lỗi: 400 ValidationError; 401/403; database error.
- Đọc: public.permissions; không ghi.

~~~sql
SELECT id, key, module, scope, description, created_at, updated_at
FROM permissions
ORDER BY key;
-- Controller retains scope IN ('organization', 'both').
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
