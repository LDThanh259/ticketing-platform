# UC06-05 — Cập nhật trạng thái thành viên

## 1. Tóm tắt chức năng

Người có quyền phù hợp đổi membership giữa active, suspended hoặc left với expectedRowVersion. Thao tác serialize theo organization/member; thay đổi status tăng row_version. Khi status hiện tại hoặc mới là left, org-scoped grants bị dọn; active owner không thể bị suspend nếu vi phạm owner invariant.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-05 |
| Name | Cập nhật trạng thái thành viên |
| Description | Người có quyền phù hợp đổi membership giữa active, suspended hoặc left với expectedRowVersion. Thao tác serialize theo organization/member; thay đổi status tăng row_version. Khi status hiện tại hoặc mới là left, org-scoped grants bị dọn; active owner không thể bị suspend nếu vi phạm owner invariant. |
| Actors | Organization manager hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | PATCH /api/v1/orgs/{orgId}/members/{userId} |
| Preconditions | Đã đăng nhập, PrivilegedMfa, route/header khớp; membership tồn tại và row version hiện tại được gửi. |
| Postconditions | Membership status được cập nhật, row_version tăng; khi liên quan left, org grants được thu hồi. |
| Basic flow | Validate header/status → BEGIN → lock organization và membership → check version/self-change/access → owner guard nếu active member rời active → UPDATE → cleanup role/permission nếu current/request là left → audit → COMMIT. |
| Alternative flow | Status không đổi thì trả member hiện tại, không tăng version. |
| Exception flow | 400 status/header sai; 403 access; 404 membership thiếu; 409 stale version, tự suspend/leave hoặc owner invariant. |
| Business rules | Status chỉ active/suspended/left; actor không thể tự suspend hoặc leave; transition involving left yêu cầu global organization manager; thay đổi khác yêu cầu identity.roles.manage.org. |
| Non-functional requirements | Optimistic version và locks ngăn ghi đè; cleanup/audit cùng transaction. |

## 3. Sequence diagram

![UC06-05 — Cập nhật trạng thái thành viên](../diagrams/sequence/by-usecase/seq-UC06-05.png)

File chỉnh sửa: [seq-UC06-05.drawio](../diagrams/sequence/by-usecase/seq-UC06-05.drawio).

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

### 5.1 Cập nhật trạng thái thành viên → PATCH /api/v1/orgs/{orgId}/members/{userId}

- Handler: AdminOrgsController.UpdateMember → PostgresOrganizationMembershipService.UpdateMemberAsync.
- Access: RequirePermission + PrivilegedMfa; transition to/from left yêu cầu identity.organizations.manage.global; transition còn lại yêu cầu identity.roles.manage.org.
- Request: { status, expectedRowVersion }; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<OrganizationMemberDto>.
- Lỗi: 400 ValidationError; 403; 404 NotFound; 409 MembershipVersionConflict/MembershipSelfChangeForbidden/OrganizationOwnerInvariantViolation.
- Đọc: public.organizations, public.users, public.organization_members, public.roles, public.permissions, public.role_permissions; ghi: public.organization_members, public.user_roles, public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Lock organization and membership; validate status, actor and expected version.
SELECT id, status FROM organizations WHERE id = @org_id FOR UPDATE;
SELECT id, status, row_version FROM organization_members
WHERE org_id = @org_id AND user_id = @user_id FOR UPDATE;
UPDATE organization_members
SET status = @status, updated_at = now(), row_version = row_version + 1
WHERE org_id = @org_id AND user_id = @user_id AND row_version = @expected_version;
-- If current or requested status is left, remove scoped user_roles/user_permissions.
-- Write organization.member.status audit.
COMMIT;
~~~

- Transaction/lock/rollback: Transaction encloses row locks, version check, owner guard, update, conditional grant cleanup and audit. Errors before commit rollback all changes.
