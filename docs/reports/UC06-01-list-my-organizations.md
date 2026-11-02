# UC06-01 — Xem các tổ chức đang tham gia

## 1. Tóm tắt chức năng

User đã đăng nhập xem organization nơi họ là member active và organization cũng đang active. Service join organization_members với organizations, sắp theo display_name; không trả membership suspended/left.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC06-01 |
| Name | Xem các tổ chức đang tham gia |
| Description | User đã đăng nhập xem organization nơi họ là member active và organization cũng đang active. Service join organization_members với organizations, sắp theo display_name; không trả membership suspended/left. |
| Actors | Người dùng đã đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/my-organizations |
| Preconditions | Đã đăng nhập và có user ID trong current-user context. |
| Postconditions | Trả danh sách OrganizationSummaryDto đang active; database không đổi. |
| Basic flow | Lấy user ID từ current-user context → SELECT org active join membership active → trả 200. |
| Alternative flow | Không có membership phù hợp thì trả list rỗng. |
| Exception flow | 401 nếu không có user ID; lỗi database theo handler chung. |
| Business rules | Chỉ organization active và membership status active được liệt kê. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC06-01 — Xem các tổ chức đang tham gia](../diagrams/sequence/by-usecase/seq-UC06-01.png)

File chỉnh sửa: [seq-UC06-01.drawio](../diagrams/sequence/by-usecase/seq-UC06-01.drawio).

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

### 5.1 Xem các tổ chức đang tham gia → GET /api/v1/identity/my-organizations

- Handler: MyOrganizationsController.Get → IOrganizationMembershipService.ListForUserAsync.
- Access: [Authorize]; user ID lấy từ ICurrentUserContext.
- Request: Không body/query.
- Response: 200 OrganizationSummaryDto[]: id, displayName, slug, status.
- Lỗi: 401; database error.
- Đọc: public.organization_members, public.organizations; không ghi.

~~~sql
SELECT o.id, o.display_name, o.slug, o.status
FROM organizations o
JOIN organization_members m ON m.org_id = o.id
WHERE m.user_id = @user_id
  AND m.status = 'active'
  AND o.status = 'active'
ORDER BY o.display_name;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
