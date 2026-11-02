# UC06-04 — Thêm thành viên vào tổ chức

## 1. Tóm tắt chức năng

Global organization manager thêm user vào organization active; membership left có thể được kích hoạt lại. Service mở transaction, khóa organization/user, kiểm tra request, ghi membership và dọn role/direct permission grant cũ trong org scope trước khi audit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-04 |
| Name | Thêm thành viên vào tổ chức |
| Description | Global organization manager thêm user vào organization active; membership left có thể được kích hoạt lại. Service mở transaction, khóa organization/user, kiểm tra request, ghi membership và dọn role/direct permission grant cũ trong org scope trước khi audit. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/orgs/{orgId}/members |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.organizations.manage.global; org active và user tồn tại. |
| Postconditions | Membership được tạo/phục hồi với status yêu cầu; assignment cũ theo organization scope được dọn. |
| Basic flow | Validate header/status → authorize global manager → BEGIN → lock/validate organization và user → INSERT hoặc reactivate membership → remove old scoped roles/permissions → audit → COMMIT. |
| Alternative flow | Membership hiện active/suspended trả conflict; status left được reactivate và version tăng. |
| Exception flow | 400 status/header sai; 403 thiếu global manage; 404 org/user thiếu; 409 org inactive, member đã tồn tại hoặc concurrent update. |
| Business rules | Status chỉ active/suspended/left; add mới mặc định active; unique (org_id,user_id) duy trì một membership. |
| Non-functional requirements | Membership, cleanup grant và audit atomic. |

## 3. Sequence diagram

![UC06-04 — Thêm thành viên vào tổ chức](../diagrams/sequence/by-usecase/seq-UC06-04.png)

File chỉnh sửa: [seq-UC06-04.drawio](../diagrams/sequence/by-usecase/seq-UC06-04.drawio).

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

## 5. Mapping hành động người dùng và database

### 5.1 Thêm thành viên vào tổ chức → POST /api/v1/orgs/{orgId}/members

- Handler: AdminOrgsController.AddMember → PostgresOrganizationMembershipService.AddMemberAsync.
- Access: RequirePermission + PrivilegedMfa; identity.organizations.manage.global.
- Request: { userId, status? = active }; X-Organization-Id nếu có phải khớp route.
- Response: 200 ApiResponse<OrganizationMemberDto>.
- Lỗi: 400 ValidationError; 403; 404 UserNotFound/NotFound; 409 Conflict.
- Đọc: public.organizations, public.users; ghi: public.organization_members, public.user_roles, public.user_permissions, public.audit_logs.

~~~sql
BEGIN;
-- Lock organization; ensure active; verify target user exists.
SELECT id, status FROM organizations WHERE id = @org_id FOR UPDATE;
SELECT 1 FROM users WHERE id = @user_id;
-- Insert membership or reactivate an existing row whose status is left.
INSERT INTO organization_members (id, org_id, user_id, status, joined_at, updated_at, row_version)
VALUES (@id, @org_id, @user_id, @status, now(), now(), 1)
ON CONFLICT (org_id, user_id) DO UPDATE
SET status = @status, joined_at = now(), updated_at = now(),
    row_version = organization_members.row_version + 1
WHERE organization_members.status = 'left';
-- Remove prior org-scoped role and permission grants; write audit rows.
COMMIT;
~~~

- Transaction/lock/rollback: BEGIN encloses validation, membership upsert, scoped assignment cleanup and audit. Duplicate non-left membership or other exception rolls back.
