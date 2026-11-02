# UC06-12 — Gỡ quyền trực tiếp của thành viên

## 1. Tóm tắt chức năng

Organization role manager xóa direct permission override đúng user, permission và org. Service khóa user/org/assignment, xóa row, kiểm tra owner invariant nếu xóa allow owner permission, audit khi có row và invalidates cache sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-12 |
| Name | Gỡ quyền trực tiếp của thành viên |
| Description | Organization role manager xóa direct permission override đúng user, permission và org. Service khóa user/org/assignment, xóa row, kiểm tra owner invariant nếu xóa allow owner permission, audit khi có row và invalidates cache sau commit. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/orgs/{orgId}/members/{userId}/permissions/{permissionId} |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.org; target member chưa left. |
| Postconditions | Direct override trong organization scope bị xóa nếu tồn tại. |
| Basic flow | Validate header → xác nhận member → BEGIN → lock user/org → validate scope/membership → lock assignment FOR UPDATE → DELETE → owner invariant → audit nếu xóa → COMMIT → invalidate cache. |
| Alternative flow | Assignment không tồn tại thì không ghi audit. |
| Exception flow | 400 header sai; 403; 404 member/permission/membership thiếu; 409 owner invariant. |
| Business rules | Không ảnh hưởng override global hoặc ở organization khác. |
| Non-functional requirements | Delete, owner check và audit atomic. |

## 3. Sequence diagram

![UC06-12 — Gỡ quyền trực tiếp của thành viên](../diagrams/sequence/by-usecase/seq-UC06-12.png)

File chỉnh sửa: [seq-UC06-12.drawio](../diagrams/sequence/by-usecase/seq-UC06-12.drawio).

## 4. Bảng dữ liệu liên quan

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| email | text NULL | Email tài khoản |
| display_name | text NULL | Tên hiển thị |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các cột khác không được truy vấn trong use case này |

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

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both; CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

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

### public.audit_logs

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| actor_user_id | uuid NULL | FK users(id) ON DELETE SET NULL |
| action | text | NOT NULL |
| target_type | text NULL | Loại đối tượng |
| target_id | uuid NULL | ID đối tượng |
| metadata_json | jsonb NULL | Metadata |
| ip_address, user_agent | text NULL | Thông tin request |
| created_at | timestamptz | NOT NULL; index theo actor/thời gian |

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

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

### public.role_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK ghép; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

## 5. Mapping hành động người dùng và database

### 5.1 Gỡ quyền trực tiếp của thành viên → DELETE /api/v1/orgs/{orgId}/members/{userId}/permissions/{permissionId}

- Handler: AdminOrgsController.RemoveMemberPermission → PostgresUserPermissionService.RemoveAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: orgId,userId,permissionId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<{ orgId, userId, permissionId, removed: true }>.
- Lỗi: 400; 403; 404 Membership not found/NotFound; 409 OrganizationOwnerInvariantViolation.
- Đọc: public.users, public.organizations, public.organization_members, public.permissions, public.roles, public.user_roles, public.role_permissions; ghi: public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Lock user and organization; validate active org and membership not left.
SELECT up.effect, p.key
FROM user_permissions up JOIN permissions p ON p.id = up.permission_id
WHERE up.user_id = @user_id AND up.permission_id = @permission_id
  AND up.org_id = @org_id FOR UPDATE OF up;
DELETE FROM user_permissions
WHERE user_id = @user_id AND permission_id = @permission_id AND org_id = @org_id;
-- If deleted owner allow permission, check last-owner invariant; audit if deleted.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction encloses locks, delete, owner invariant and audit. Failure rolls back; cache invalidation after commit.
