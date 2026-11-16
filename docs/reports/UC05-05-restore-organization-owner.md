# UC05-05 — Gán / khôi phục chủ tổ chức

## 1. Tóm tắt chức năng

Global manager gán owner hợp lệ cho organization active hiện không có valid owner. Service khóa organization và owner role, kiểm tra user active và membership; nếu membership vắng mặt hoặc left thì phục hồi membership và dọn assignment cũ, sau đó cấp org_owner. Owner restore và audit nằm cùng transaction.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-05 |
| Name | Gán / khôi phục chủ tổ chức |
| Description | Global manager gán owner hợp lệ cho organization active hiện không có valid owner. Service khóa organization và owner role, kiểm tra user active và membership; nếu membership vắng mặt hoặc left thì phục hồi membership và dọn assignment cũ, sau đó cấp org_owner. Owner restore và audit nằm cùng transaction. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/organizations/{id}/owner |
| Preconditions | Đã đăng nhập, có identity.organizations.manage.global; organization active chưa có valid owner; user active; role org_owner tồn tại. |
| Postconditions | Owner grant và membership hợp lệ được tạo/phục hồi; audit owner.restore và role.assign được ghi. |
| Basic flow | So khớp header → BEGIN → kiểm tra user active → khóa org_owner role và organization → xác nhận org active/chưa có owner → khóa membership → phục hồi membership nếu absent/left và dọn scoped grants cũ → cấp owner role → xác nhận valid owner → audit → COMMIT. |
| Alternative flow | Nếu membership absent hoặc left, service dọn scoped grant cũ; sau đó membership được insert/đặt thành active. |
| Exception flow | 400 header không khớp; 404 user/organization/role thiếu; 409 org disabled, đã có owner hoặc invariant fail. |
| Business rules | Chỉ active organization chưa có valid active owner được khôi phục; user phải active. |
| Non-functional requirements | Row locks ngăn hai lần recovery đồng thời; transaction atomic. |

## 3. Sequence diagram

![UC05-05 — Gán / khôi phục chủ tổ chức](../diagrams/sequence/by-usecase/seq-UC05-05.png)

File chỉnh sửa: [seq-UC05-05.drawio](../diagrams/sequence/by-usecase/seq-UC05-05.drawio).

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

### 5.1 Gán / khôi phục chủ tổ chức → POST /api/v1/identity/organizations/{id}/owner

- Handler: AdminOrganizationsController.RestoreOwner → PostgresOrganizationLifecycleService.RestoreOwnerAsync.
- Access: RequirePermission identity.organizations.manage.global.
- Request: { ownerUserId }; X-Organization-Id tùy chọn, nếu có phải khớp route.
- Response: 200 ApiResponse<OrganizationDto>.
- Lỗi: 400 ValidationError; 404 NotFound; 409 OrganizationAlreadyHasValidOwner/OrganizationOwnerInvariantViolation; 401/403.
- Đọc: public.organizations, public.users, public.roles, public.permissions, public.role_permissions, public.organization_members; ghi: public.organization_members, public.user_roles, public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
SELECT id FROM users WHERE id = @owner_user_id AND status = 'active';
SELECT id FROM roles WHERE name = 'org_owner' AND scope = 'organization' LIMIT 1;
-- Lock role, organization and candidate membership; require active org without valid owner.
SELECT status FROM organization_members
WHERE org_id = @org_id AND user_id = @owner_user_id FOR UPDATE;
-- If membership is absent or left, restore active membership and clear stale scoped assignments.
INSERT INTO organization_members (id, org_id, user_id, status, joined_at, updated_at, row_version)
VALUES (@membership_id, @org_id, @owner_user_id, 'active', now(), now(), 1)
ON CONFLICT (org_id, user_id) DO UPDATE
SET status = 'active', updated_at = now(), row_version = organization_members.row_version + 1;
INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
VALUES (@id, @owner_user_id, @owner_role_id, @org_id, @actor_id, now(), 1)
ON CONFLICT DO NOTHING;
-- Validate active owner and write owner.restore / role.assign audit rows.
COMMIT;
~~~

- Transaction/lock/rollback: BEGIN encloses row locks, membership/grant writes, invariant checks and audit. Any validation failure before COMMIT rolls back. Existing membership is set to active; stale org-scoped assignments are cleared only when membership was absent or left.
