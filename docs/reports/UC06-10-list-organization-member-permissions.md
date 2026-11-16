# UC06-10 — Xem quyền trực tiếp của thành viên

## 1. Tóm tắt chức năng

Organization role manager xem direct permission override của member tại organization scope. Controller xác nhận member chưa left; service join user_permissions và permissions, lọc org_id chính xác.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-10 |
| Name | Xem quyền trực tiếp của thành viên |
| Description | Organization role manager xem direct permission override của member tại organization scope. Controller xác nhận member chưa left; service join user_permissions và permissions, lọc org_id chính xác. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/orgs/{orgId}/members/{userId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.org; target là member chưa left. |
| Postconditions | Trả scoped direct permission list; database không đổi. |
| Basic flow | Validate header → authorize → xác nhận member → SELECT scoped overrides → 200. |
| Alternative flow | Không có override thì trả list rỗng. |
| Exception flow | 400 header sai; 403; 404 membership not found; 409 org inactive. |
| Business rules | Chỉ direct permission allow/deny theo organization; không trả inherited role permissions. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-10 — Xem quyền trực tiếp của thành viên](../diagrams/sequence/by-usecase/seq-UC06-10.png)

File chỉnh sửa: [seq-UC06-10.drawio](../diagrams/sequence/by-usecase/seq-UC06-10.drawio).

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

### public.user_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| permission_id | uuid | NOT NULL; FK permissions(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL là global |
| effect | text | NOT NULL, DEFAULT allow; CHECK allow/deny |
| assigned_by | uuid NULL | Actor cấp quyền |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| (user_id, permission_id, org_id) | — | Partial UNIQUE index cho global và organization scope |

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

### 5.1 Xem quyền trực tiếp của thành viên → GET /api/v1/orgs/{orgId}/members/{userId}/permissions

- Handler: AdminOrgsController.GetMemberPermissions → IUserPermissionService.ListAtScopeAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: orgId,userId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<IReadOnlyList<UserPermissionAssignment>>.
- Lỗi: 400; 401/403; 404 Membership not found; database error.
- Đọc: public.organizations, public.organization_members, public.user_permissions, public.permissions; không ghi.

~~~sql
SELECT up.user_id, up.permission_id, up.org_id, p.key, up.effect, up.assigned_by, up.assigned_at
FROM user_permissions up
JOIN permissions p ON p.id = up.permission_id
WHERE up.user_id = @user_id AND up.org_id IS NOT DISTINCT FROM @org_id
ORDER BY p.key;
~~~

- Transaction/lock/rollback: Organization/member check và SELECT only; không transaction ghi hoặc rollback.
