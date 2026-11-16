# UC06-08 — Gán vai trò thành viên

## 1. Tóm tắt chức năng

Organization role manager cấp role có scope organization cho member trong org hiện tại. Service khóa user/role/organization, xác nhận org active và membership chưa left, insert grant idempotently, audit và invalidates cache sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-08 |
| Name | Gán vai trò thành viên |
| Description | Organization role manager cấp role có scope organization cho member trong org hiện tại. Service khóa user/role/organization, xác nhận org active và membership chưa left, insert grant idempotently, audit và invalidates cache sau commit. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/orgs/{orgId}/members/{userId}/roles |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.org; target là member chưa left; role scope organization. |
| Postconditions | Scoped user_roles grant tồn tại; audit ghi nếu mới insert. |
| Basic flow | Validate route/header/body org match → xác nhận member → BEGIN → lock user/role/org → validate active org/member/scope → INSERT grant → audit khi insert → COMMIT → invalidate cache. |
| Alternative flow | Grant đã tồn tại: PostgreSQL duplicate-key được xử lý thành no-op; không ghi audit duplicate. |
| Exception flow | 400 org IDs không khớp; 403 thiếu permission; 404 member/role/user thiếu; 409 scope/invariant conflict. |
| Business rules | org_id bắt buộc lấy từ route; role phải organization scope; user phải member và chưa left. |
| Non-functional requirements | Grant và audit atomic; cache invalidation sau commit. |

## 3. Sequence diagram

![UC06-08 — Gán vai trò thành viên](../diagrams/sequence/by-usecase/seq-UC06-08.png)

File chỉnh sửa: [seq-UC06-08.drawio](../diagrams/sequence/by-usecase/seq-UC06-08.drawio).

## 4. Bảng dữ liệu liên quan

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| email | text NULL | Email tài khoản |
| display_name | text NULL | Tên hiển thị |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các cột khác không được truy vấn trong use case này |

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

### public.permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both; CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

### public.role_permissions

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK ghép; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

## 5. Mapping hành động người dùng và database

### 5.1 Gán vai trò thành viên → POST /api/v1/orgs/{orgId}/members/{userId}/roles

- Handler: AdminOrgsController.AssignMemberRole → PostgresUserRoleService.AssignAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: { roleId, orgId? }; orgId body/header nếu có phải khớp route.
- Response: 200 ApiResponse<{ orgId, userId, roleId, assigned: true }>.
- Lỗi: 400 ValidationError; 403; 404 NotFound/Membership not found; 409 scope/invariant conflict.
- Đọc: public.users, public.roles, public.organizations, public.organization_members, public.permissions, public.role_permissions; ghi: public.user_roles, public.audit_logs.

~~~sql
BEGIN;
-- Lock user, role, organization; validate organization active,
-- membership not left, and role scope = organization.
INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
VALUES (@id, @user_id, @role_id, @org_id, @actor_id, now(), 1);
-- Service catches duplicate-key (23505) and treats it as an idempotent no-op.
-- If inserted, write role.assign audit.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao locks, validations, insert và audit. Error rollback; permission cache invalidation chạy sau commit.
