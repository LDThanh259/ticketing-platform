# UC05-02 — Xem chi tiết tổ chức

## 1. Tóm tắt chức năng

Người có quyền global hoặc organization role-management đọc OrganizationDto theo ID. Nếu request có X-Organization-Id thì giá trị phải khớp route; service thực hiện SELECT theo id và trả 404 nếu không tồn tại.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-02 |
| Name | Xem chi tiết tổ chức |
| Description | Người có quyền global hoặc organization role-management đọc OrganizationDto theo ID. Nếu request có X-Organization-Id thì giá trị phải khớp route; service thực hiện SELECT theo id và trả 404 nếu không tồn tại. |
| Actors | Quản trị viên / vận hành hoặc organization manager. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/organizations/{id} |
| Preconditions | Đã đăng nhập; có identity.organizations.read.global, identity.organizations.manage.global hoặc identity.roles.manage.org tại organization đích. |
| Postconditions | Trả OrganizationDto; database không đổi. |
| Basic flow | So khớp organization header nếu có → authorize actor → SELECT organization theo id → 200. |
| Alternative flow | Header không được gửi thì route ID là scope. |
| Exception flow | 400 nếu header không khớp; 403 nếu thiếu quyền; 404 nếu organization không tồn tại. |
| Business rules | Không dùng header để thay thế id trong route. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC05-02 — Xem chi tiết tổ chức](../diagrams/sequence/by-usecase/seq-UC05-02.png)

File chỉnh sửa: [seq-UC05-02.drawio](../diagrams/sequence/by-usecase/seq-UC05-02.drawio).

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

Quan hệ dữ liệu: Các FK được nêu tại từng bảng; actor/request IDs không có FK nếu schema không khai báo.

## 5. Mapping hành động người dùng và database

### 5.1 Xem chi tiết tổ chức → GET /api/v1/identity/organizations/{id}

- Handler: AdminOrganizationsController.Get → IOrganizationLifecycleService.GetAsync.
- Access: [Authorize]; global read/manage hoặc identity.roles.manage.org tại route organization.
- Request: id trong route; X-Organization-Id tùy chọn.
- Response: 200 ApiResponse<OrganizationDto>.
- Lỗi: 400 ValidationError; 401/403; 404 NotFound.
- Đọc: public.organizations; không ghi.

~~~sql
SELECT id, legal_name, display_name, status, version, slug, created_at, updated_at
FROM organizations
WHERE id = @id;
~~~

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
