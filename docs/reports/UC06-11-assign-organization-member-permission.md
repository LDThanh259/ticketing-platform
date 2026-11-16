# UC06-11 — Gán quyền trực tiếp cho thành viên

## 1. Tóm tắt chức năng

Organization role manager upsert direct permission allow/deny cho member tại org scope. Service khóa user/org, xác nhận org active, member chưa left và permission có scope organization/both; ghi assignment/audit atomic và invalidates cache sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-11 |
| Name | Gán quyền trực tiếp cho thành viên |
| Description | Organization role manager upsert direct permission allow/deny cho member tại org scope. Service khóa user/org, xác nhận org active, member chưa left và permission có scope organization/both; ghi assignment/audit atomic và invalidates cache sau commit. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/orgs/{orgId}/members/{userId}/permissions |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.roles.manage.org; target member chưa left; permission hợp lệ cho organization scope. |
| Postconditions | Direct scoped override được tạo hoặc effect được cập nhật. |
| Basic flow | Validate header/body org match → xác nhận member → BEGIN → lock user/org → validate permission/effect/scope → upsert → owner invariant nếu grant owner allow → audit → COMMIT → invalidate cache. |
| Alternative flow | Existing same user/permission/org assignment được upsert effect mới. |
| Exception flow | 400 IDs/effect không hợp lệ; 403; 404 member/permission thiếu; 409 owner invariant. |
| Business rules | Effect chỉ allow/deny; permission scope phải organization/both; org_id lấy từ route. |
| Non-functional requirements | Upsert, invariant và audit atomic; cache invalidation sau commit. |

## 3. Sequence diagram

![UC06-11 — Gán quyền trực tiếp cho thành viên](../diagrams/sequence/by-usecase/seq-UC06-11.png)

File chỉnh sửa: [seq-UC06-11.drawio](../diagrams/sequence/by-usecase/seq-UC06-11.drawio).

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

### 5.1 Gán quyền trực tiếp cho thành viên → POST /api/v1/orgs/{orgId}/members/{userId}/permissions

- Handler: AdminOrgsController.AssignMemberPermission → PostgresUserPermissionService.AssignAsync.
- Access: RequirePermission + PrivilegedMfa; identity.roles.manage.org tại org.
- Request: { permissionId, orgId?, effect? = allow }; orgId phải khớp route nếu có.
- Response: 200 ApiResponse<{ orgId, userId, permissionId, effect, assigned: true }>.
- Lỗi: 400 ValidationError; 403; 404 NotFound/Membership not found; 409 owner invariant.
- Đọc: public.users, public.organizations, public.organization_members, public.permissions, public.roles, public.user_roles, public.role_permissions; ghi: public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Lock user and organization; validate org active, membership not left,
-- permission scope and effect allow/deny.
INSERT INTO user_permissions (id, user_id, permission_id, org_id, effect, assigned_by, assigned_at, row_version)
VALUES (@id, @user_id, @permission_id, @org_id, @effect, @actor_id, now(), 1)
ON CONFLICT (user_id, permission_id, org_id) WHERE org_id IS NOT NULL
DO UPDATE SET effect = EXCLUDED.effect, assigned_by = EXCLUDED.assigned_by,
              assigned_at = now(), row_version = user_permissions.row_version + 1;
-- Validate owner invariant when granting the owner permission; write audit.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao scope validation, upsert, owner check và audit. Cache invalidation sau commit; lỗi rollback.
