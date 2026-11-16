# UC05-04 — Tạo tổ chức

## 1. Tóm tắt chức năng

Global organization manager tạo organization và gán owner active cùng org_owner role. Service dùng một transaction cho organization, membership, role assignment và audit; lỗi bất kỳ trước commit rollback toàn bộ.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-04 |
| Name | Tạo tổ chức |
| Description | Global organization manager tạo organization và gán owner active cùng org_owner role. Service dùng một transaction cho organization, membership, role assignment và audit; lỗi bất kỳ trước commit rollback toàn bộ. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/organizations |
| Preconditions | Đã đăng nhập, có identity.organizations.manage.global; tên và slug hợp lệ; ownerUserId trỏ tới user active; role org_owner đã được seed. |
| Postconditions | Organization active cùng active owner membership/role được tạo và audit được ghi. |
| Basic flow | Validate names/slug/owner → BEGIN → xác nhận user active → INSERT organization → INSERT membership → tìm org_owner role và INSERT user_roles → kiểm tra owner invariant → ghi audit → COMMIT. |
| Alternative flow | Slug null được phép; duplicate slug trả conflict. |
| Exception flow | 400 nếu ownerUserId thiếu hoặc dữ liệu không hợp lệ; 404 nếu owner/role không tồn tại; 409 nếu slug trùng hoặc owner invariant fail. |
| Business rules | Slug chỉ chữ thường, số và dấu gạch nối; owner phải active; tạo organization phải có owner hợp lệ. |
| Non-functional requirements | All-or-nothing transaction. |

## 3. Sequence diagram

![UC05-04 — Tạo tổ chức](../diagrams/sequence/by-usecase/seq-UC05-04.png)

File chỉnh sửa: [seq-UC05-04.drawio](../diagrams/sequence/by-usecase/seq-UC05-04.drawio).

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

### 5.1 Tạo tổ chức → POST /api/v1/identity/organizations

- Handler: AdminOrganizationsController.Create → PostgresOrganizationLifecycleService.CreateAsync.
- Access: RequirePermission identity.organizations.manage.global.
- Request: { legalName, displayName, slug?, ownerUserId }.
- Response: 201 ApiResponse<OrganizationDto>.
- Lỗi: 400 ValidationError; 404 NotFound; 409 Conflict khi slug trùng/owner invariant; 401/403.
- Đọc: public.users, public.roles, public.permissions, public.role_permissions; ghi: public.organizations, public.organization_members, public.user_roles, public.audit_logs.

~~~sql
BEGIN;
SELECT id FROM users WHERE id = @owner_id AND status = 'active';
INSERT INTO organizations (id, legal_name, display_name, status, version, slug, created_at, updated_at)
VALUES (@id, @legal_name, @display_name, 'active', 1, @slug, now(), now());
INSERT INTO organization_members (id, org_id, user_id, status, joined_at, updated_at, row_version)
VALUES (@member_id, @id, @owner_id, 'active', now(), now(), 1);
-- Resolve organization-scoped role named org_owner, then:
INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
VALUES (@grant_id, @owner_id, @owner_role_id, @id, @actor_id, now(), 1);
-- Check owner invariant and insert organization.member.add / role.assign audit rows.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction bao owner validation, inserts, invariant check và audit. Unique violation 23505 trên slug được map thành 409; transaction rollback.
