# UC06-03 — Tìm người để thêm vào tổ chức

## 1. Tóm tắt chức năng

Global organization manager tìm user chưa là member hiện hành của organization. Service trả user nếu không có membership hoặc membership status left; không lọc theo user status.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-03 |
| Name | Tìm người để thêm vào tổ chức |
| Description | Global organization manager tìm user chưa là member hiện hành của organization. Service trả user nếu không có membership hoặc membership status left; không lọc theo user status. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/orgs/{orgId}/members/candidates |
| Preconditions | Đã đăng nhập, PrivilegedMfa, có identity.organizations.manage.global; organization active và header khớp route. |
| Postconditions | Trả OrganizationUserCandidateDto list; database không đổi. |
| Basic flow | Validate header → authorize global org manager → xác nhận organization active → SELECT user không có membership khác left → trả 200. |
| Alternative flow | Không có candidate thì trả list rỗng. |
| Exception flow | 400 header sai; 403 thiếu global manager; 404 organization thiếu; 409 organization disabled. |
| Business rules | Membership active/suspended loại user khỏi candidate; membership left không loại user. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-03 — Tìm người để thêm vào tổ chức](../diagrams/sequence/by-usecase/seq-UC06-03.png)

File chỉnh sửa: [seq-UC06-03.drawio](../diagrams/sequence/by-usecase/seq-UC06-03.drawio).

## 4. Bảng dữ liệu liên quan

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

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

## 5. Mapping hành động người dùng và database

### 5.1 Tìm người để thêm vào tổ chức → GET /api/v1/orgs/{orgId}/members/candidates

- Handler: AdminOrgsController.ListCandidates → IOrganizationMembershipService.ListUserCandidatesAsync.
- Access: RequirePermission + PrivilegedMfa; identity.organizations.manage.global.
- Request: orgId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<OrganizationUserCandidateDto[]> gồm id,email,displayName,status.
- Lỗi: 400; 401/403; 404; 409.
- Đọc: public.organizations, public.users, public.organization_members; không ghi.

~~~sql
SELECT u.id, u.email, u.display_name, u.status
FROM users u
WHERE NOT EXISTS (
  SELECT 1 FROM organization_members m
  WHERE m.org_id = @org_id AND m.user_id = u.id AND m.status <> 'left'
)
ORDER BY u.display_name, u.email;
~~~

- Transaction/lock/rollback: Service kiểm tra organization active rồi SELECT; không transaction ghi hoặc rollback.
