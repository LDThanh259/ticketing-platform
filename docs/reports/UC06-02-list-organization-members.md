# UC06-02 — Xem thành viên tổ chức

## 1. Tóm tắt chức năng

Người có quyền xem member list đọc thành viên của organization active. Global organization reader/manager được xem cả membership left; quyền scoped identity.users.read.org hoặc identity.roles.manage.org chỉ thấy membership chưa left.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-02 |
| Name | Xem thành viên tổ chức |
| Description | Người có quyền xem member list đọc thành viên của organization active. Global organization reader/manager được xem cả membership left; quyền scoped identity.users.read.org hoặc identity.roles.manage.org chỉ thấy membership chưa left. |
| Actors | Organization owner/member có quyền hoặc quản trị viên toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/orgs/{orgId}/members |
| Preconditions | Đã đăng nhập, PrivilegedMfa; route/header organization khớp; có quyền global read/manage hoặc scoped users.read/roles.manage. |
| Postconditions | Trả OrganizationMemberDto list; database không đổi. |
| Basic flow | Validate header → xác định quyền và includeLeft → xác nhận org active → SELECT members join users theo org → trả 200. |
| Alternative flow | Danh sách rỗng nếu không có member phù hợp. |
| Exception flow | 400 header sai; 403 thiếu quyền; 404 organization thiếu; 409 organization disabled. |
| Business rules | includeLeft chỉ true cho global reader/manager; member reader theo org không thấy status left. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-02 — Xem thành viên tổ chức](../diagrams/sequence/by-usecase/seq-UC06-02.png)

File chỉnh sửa: [seq-UC06-02.drawio](../diagrams/sequence/by-usecase/seq-UC06-02.drawio).

## 4. Bảng dữ liệu liên quan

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

### 5.1 Xem thành viên tổ chức → GET /api/v1/orgs/{orgId}/members

- Handler: AdminOrgsController.ListMembers → IOrganizationMembershipService.ListMembersAsync.
- Access: RequirePermission + PrivilegedMfa; global organizations.read/manage hoặc org users.read/roles.manage.
- Request: orgId trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<OrganizationMemberDto[]> gồm membership/user IDs, email/displayName, status, timestamps, rowVersion.
- Lỗi: 400 ValidationError; 401/403; 404; 409 nếu organization disabled.
- Đọc: public.organizations, public.organization_members, public.users; không ghi.

~~~sql
SELECT m.id, m.org_id, m.user_id, u.email, u.display_name,
       m.status, m.joined_at, m.updated_at, m.row_version
FROM organization_members m
JOIN users u ON u.id = m.user_id
WHERE m.org_id = @org_id
  AND (@include_left OR m.status <> 'left')
ORDER BY u.display_name, u.email;
~~~

- Transaction/lock/rollback: Service kiểm tra organization active rồi SELECT; không transaction ghi hoặc rollback.
