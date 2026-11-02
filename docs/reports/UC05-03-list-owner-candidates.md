# UC05-03 — Tìm người có thể làm chủ tổ chức

## 1. Tóm tắt chức năng

Global organization manager tra cứu user đang active để chọn owner. Service lọc public.users theo status active, trả id/email/display_name/status và sắp theo display name rồi email.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-03 |
| Name | Tìm người có thể làm chủ tổ chức |
| Description | Global organization manager tra cứu user đang active để chọn owner. Service lọc public.users theo status active, trả id/email/display_name/status và sắp theo display name rồi email. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/organizations/owner-candidates |
| Preconditions | Đã đăng nhập, PrivilegedMfa và có identity.organizations.manage.global. |
| Postconditions | Trả danh sách active user candidates; database không đổi. |
| Basic flow | Authorize → SELECT active users → sắp xếp theo display_name,email → trả 200. |
| Alternative flow | Không có active user thì trả list rỗng. |
| Exception flow | 401/403; lỗi database theo handler chung. |
| Business rules | Chỉ status=active; endpoint không kiểm tra candidate đang là owner của organization cụ thể. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC05-03 — Tìm người có thể làm chủ tổ chức](../diagrams/sequence/by-usecase/seq-UC05-03.png)

File chỉnh sửa: [seq-UC05-03.drawio](../diagrams/sequence/by-usecase/seq-UC05-03.drawio).

## 4. Bảng dữ liệu liên quan

### public.users

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| email | text NULL | Email tài khoản |
| display_name | text NULL | Tên hiển thị |
| status | text | NOT NULL; CHECK active/locked/banned/disabled/pending |
| — | — | Các cột khác không được truy vấn trong use case này |

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

## 5. Mapping hành động người dùng và database

### 5.1 Tìm người có thể làm chủ tổ chức → GET /api/v1/identity/organizations/owner-candidates

- Handler: AdminOrganizationsController.OwnerCandidates → IOrganizationLifecycleService.ListOwnerCandidatesAsync.
- Access: RequirePermission identity.organizations.manage.global.
- Request: Không body/query.
- Response: 200 OrganizationUserCandidateDto[] gồm id,email,displayName,status.
- Lỗi: 401/403; database error.
- Đọc: public.users; không ghi.

~~~sql
SELECT id, email, display_name, status
FROM users
WHERE status = 'active'
ORDER BY display_name, email;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
