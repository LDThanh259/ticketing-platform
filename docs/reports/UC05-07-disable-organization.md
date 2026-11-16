# UC05-07 — Vô hiệu hóa tổ chức

## 1. Tóm tắt chức năng

Global manager vô hiệu hóa organization bằng expected version. Service khóa organization, kiểm tra owner invariant, đổi status thành disabled và tăng version; request thiếu version bị từ chối ở controller.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-07 |
| Name | Vô hiệu hóa tổ chức |
| Description | Global manager vô hiệu hóa organization bằng expected version. Service khóa organization, kiểm tra owner invariant, đổi status thành disabled và tăng version; request thiếu version bị từ chối ở controller. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/organizations/{id}/disable |
| Preconditions | Đã đăng nhập, có identity.organizations.manage.global; request mang expectedVersion/rowVersion hiện tại. |
| Postconditions | Organization có status disabled và version tăng một. |
| Basic flow | So khớp header → lấy effective version → BEGIN → khóa organization → kiểm tra version và owner invariant → UPDATE status/version/time → COMMIT. |
| Alternative flow | Không có alternative flow. |
| Exception flow | 400 nếu version thiếu/header sai; 404 nếu org không tồn tại; 409 stale version hoặc owner invariant. |
| Business rules | Mọi membership operation tiếp theo yêu cầu organization active sẽ bị từ chối. |
| Non-functional requirements | Lock và version check serialize thao tác lifecycle cạnh tranh. |

## 3. Sequence diagram

![UC05-07 — Vô hiệu hóa tổ chức](../diagrams/sequence/by-usecase/seq-UC05-07.png)

File chỉnh sửa: [seq-UC05-07.drawio](../diagrams/sequence/by-usecase/seq-UC05-07.drawio).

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

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| email | text NULL | Email tài khoản |
| display_name | text NULL | Tên hiển thị |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các cột khác không được truy vấn trong use case này |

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

### 5.1 Vô hiệu hóa tổ chức → POST /api/v1/identity/organizations/{id}/disable

- Handler: AdminOrganizationsController.Disable → PostgresOrganizationLifecycleService.DisableAsync.
- Access: RequirePermission identity.organizations.manage.global.
- Request: { expectedVersion? | rowVersion? }; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<OrganizationDto>.
- Lỗi: 400 ValidationError; 404 NotFound; 409 Conflict/OrganizationOwnerInvariantViolation; 401/403.
- Đọc: public.organizations, public.organization_members, public.users, public.user_roles, public.roles, public.role_permissions, public.permissions; ghi: public.organizations.

~~~sql
BEGIN;
-- Lock organization row, check version, then verify the owner invariant.
UPDATE organizations
SET status = 'disabled', version = version + 1, updated_at = now()
WHERE id = @id AND version = @expected_version
RETURNING id, legal_name, display_name, status, version, slug, created_at, updated_at;
COMMIT;
~~~

- Transaction/lock/rollback: BEGIN bao row lock, version check, owner guard và UPDATE. Conflict/invariant failure trước COMMIT rollback; audit DML không được xác nhận trong service path.
