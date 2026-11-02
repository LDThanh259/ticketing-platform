# UC06-07 — Xem vai trò thành viên

## 1. Tóm tắt chức năng

Organization role manager xem role assignments của member trong organization hiện tại. Controller xác nhận membership chưa left, service đọc toàn bộ user role assignments rồi lọc orgId tại application layer.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-07 |
| Name | Xem vai trò thành viên |
| Description | Organization role manager xem role assignments của member trong organization hiện tại. Controller xác nhận membership chưa left, service đọc toàn bộ user role assignments rồi lọc orgId tại application layer. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/orgs/{orgId}/members/{userId}/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.org trong org; header khớp; target là member chưa left. |
| Postconditions | Trả danh sách role assignment của member tại org; database không đổi. |
| Basic flow | Validate header → authorize → IsMemberAsync → SELECT assignments join roles → lọc OrgId=route → 200. |
| Alternative flow | Không có scoped roles thì trả list rỗng. |
| Exception flow | 400 header sai; 403 thiếu quyền; 404 target không phải member; 409 org inactive. |
| Business rules | Chỉ trả org-scoped assignment; global roles không xuất hiện. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-07 — Xem vai trò thành viên](../diagrams/sequence/by-usecase/seq-UC06-07.png)

File chỉnh sửa: [seq-UC06-07.drawio](../diagrams/sequence/by-usecase/seq-UC06-07.drawio).

## 4. Bảng dữ liệu liên quan

### public.organizations

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| legal_name | text | NOT NULL |
| display_name | text | NOT NULL |
| status | text | NOT NULL, DEFAULT active |
| version | integer | NOT NULL, DEFAULT 1 |
| slug | text NULL | UNIQUE partial index khi khác NULL |
| created_at, updated_at | timestamptz | NOT NULL |

### public.organization_members

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| org_id | uuid | NOT NULL; FK organizations(id) ON DELETE CASCADE |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| status | text | NOT NULL, DEFAULT active; CHECK active/suspended/left |
| joined_at, updated_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (org_id, user_id) | — | UNIQUE |

### public.user_roles

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| role_id | uuid | NOT NULL; FK roles(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL là global |
| assigned_by | uuid NULL | Actor cấp quyền |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (user_id, role_id, org_id) | — | Partial UNIQUE index cho global và organization scope |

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

### 5.1 Xem vai trò thành viên → GET /api/v1/orgs/{orgId}/members/{userId}/roles

- Handler: AdminOrgsController.GetMemberRoles → IUserRoleService.ListForUserAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: orgId và userId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<IReadOnlyList<UserRoleAssignment>>.
- Lỗi: 400; 401/403; 404 Membership not found; 409 organization disabled.
- Đọc: public.organizations, public.organization_members, public.user_roles, public.roles; không ghi.

~~~sql
SELECT ur.user_id, ur.role_id, ur.org_id, r.name, r.scope, r.permission_version, ur.assigned_by, ur.assigned_at
FROM user_roles ur
JOIN roles r ON r.id = ur.role_id
WHERE ur.user_id = @user_id
ORDER BY r.name;
-- Controller returns rows where org_id = @org_id.
~~~

- Transaction/lock/rollback: Organization/member checks and SELECT only; không transaction ghi hoặc rollback.
