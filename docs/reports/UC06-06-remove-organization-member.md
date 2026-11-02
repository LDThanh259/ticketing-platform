# UC06-06 — Loại thành viên khỏi tổ chức

## 1. Tóm tắt chức năng

Global organization manager loại member bằng cách chuyển status sang left; membership row vẫn được giữ. Handler gọi UpdateMemberAsync với status left và expected row version, do đó cleanup grant, owner guard và audit đi theo cùng transaction path.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-06 |
| Name | Loại thành viên khỏi tổ chức |
| Description | Global organization manager loại member bằng cách chuyển status sang left; membership row vẫn được giữ. Handler gọi UpdateMemberAsync với status left và expected row version, do đó cleanup grant, owner guard và audit đi theo cùng transaction path. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | DELETE /api/v1/orgs/{orgId}/members/{userId}?rowVersion={n} |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.organizations.manage.global; membership và rowVersion hợp lệ. |
| Postconditions | Membership chuyển sang left; organization-scoped role/direct permission grant bị thu hồi. |
| Basic flow | Validate header → authorize global manager → đọc rowVersion query → gọi UpdateMemberAsync(status=left) → commit membership/cleanup/audit → 204. |
| Alternative flow | Member đã left: service trả theo status no-op nếu version còn khớp. |
| Exception flow | 400 nếu rowVersion/header sai; 403 thiếu global manager; 404 membership thiếu; 409 stale version, self-leave hoặc owner invariant. |
| Business rules | DELETE là soft removal; không xóa organization_members row. |
| Non-functional requirements | Version, owner guard, grant cleanup và audit cùng transaction. |

## 3. Sequence diagram

![UC06-06 — Loại thành viên khỏi tổ chức](../diagrams/sequence/by-usecase/seq-UC06-06.png)

File chỉnh sửa: [seq-UC06-06.drawio](../diagrams/sequence/by-usecase/seq-UC06-06.drawio).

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

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| email | text NULL | Email tài khoản |
| display_name | text NULL | Tên hiển thị |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các cột khác không được truy vấn trong use case này |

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

### 5.1 Loại thành viên khỏi tổ chức → DELETE /api/v1/orgs/{orgId}/members/{userId}?rowVersion={n}

- Handler: AdminOrgsController.DeleteMember → IOrganizationMembershipService.RemoveMemberAsync → UpdateMemberAsync.
- Access: RequirePermission + PrivilegedMfa; identity.organizations.manage.global.
- Request: orgId/userId trong route; rowVersion bắt buộc qua query; X-Organization-Id tùy chọn.
- Response: 204 No Content.
- Lỗi: 400 ValidationError; 403; 404 NotFound; 409 MembershipVersionConflict/MembershipSelfChangeForbidden/OrganizationOwnerInvariantViolation.
- Đọc: public.organizations, public.users, public.organization_members, public.roles, public.permissions, public.role_permissions; ghi: public.organization_members, public.user_roles, public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Same versioned status path as PATCH:
UPDATE organization_members
SET status = 'left', updated_at = now(), row_version = row_version + 1
WHERE org_id = @org_id AND user_id = @user_id AND row_version = @row_version;
-- Check last-owner invariant; delete scoped user_roles and user_permissions;
-- write organization.member.status and grant removal audit rows.
COMMIT;
~~~

- Transaction/lock/rollback: Delegates to UpdateMemberAsync. Transaction atomically changes status, checks owner, removes scoped assignments and audits. Failure rolls back; success returns 204.
