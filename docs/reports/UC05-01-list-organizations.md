# UC05-01 — Tra cứu danh sách tổ chức

## 1. Tóm tắt chức năng

Người dùng có quyền global xem toàn bộ organization; người có quyền phù hợp theo organization nhận các summary mà họ được phép quản lý hoặc đọc. Handler chọn lifecycle DTO hay summary DTO dựa trên quyền; các nhánh chỉ đọc.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-01 |
| Name | Tra cứu danh sách tổ chức |
| Description | Người dùng có quyền global xem toàn bộ organization; người có quyền phù hợp theo organization nhận các summary mà họ được phép quản lý hoặc đọc. Handler chọn lifecycle DTO hay summary DTO dựa trên quyền; các nhánh chỉ đọc. |
| Actors | Quản trị viên / vận hành hoặc người có quyền organization. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/organizations |
| Preconditions | Đã đăng nhập. Global reader/manager hoặc có quyền đọc user/quản lý role ở ít nhất một organization. |
| Postconditions | Trả danh sách organization hoặc summary phù hợp; database không đổi. |
| Basic flow | Kiểm tra identity.organizations.read.global/manage.global → nếu có đọc đầy đủ; nếu không đọc organization active và lọc qua authorization decision → trả 200. |
| Alternative flow | Không có organization phù hợp thì trả list rỗng. |
| Exception flow | 401 nếu chưa đăng nhập; lỗi database/authorization theo handler chung. |
| Business rules | Global permission trả OrganizationDto đầy đủ; nhánh org-scope chỉ trả summary cho org có identity.users.read.org hoặc identity.roles.manage.org. |
| Non-functional requirements | Read-only; không có DML để rollback. |

## 3. Sequence diagram

![UC05-01 — Tra cứu danh sách tổ chức](../diagrams/sequence/by-usecase/seq-UC05-01.png)

File chỉnh sửa: [seq-UC05-01.drawio](../diagrams/sequence/by-usecase/seq-UC05-01.drawio).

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

### 5.1 Tra cứu danh sách tổ chức → GET /api/v1/identity/organizations

- Handler: AdminOrganizationsController.List → IOrganizationLifecycleService.ListAsync hoặc IOrganizationMembershipService.ListManageableOrganizationsAsync.
- Access: [Authorize]; global identity.organizations.read.global/manage.global hoặc scoped identity.users.read.org/identity.roles.manage.org.
- Request: Không body/query.
- Response: 200 ApiResponse<IReadOnlyList<OrganizationDto>> với global access; hoặc danh sách OrganizationSummaryDto theo scoped access.
- Lỗi: 401; database/authorization service error.
- Đọc: public.organizations; nhánh scoped access lọc các organization active bằng authorization decision; không ghi.

~~~sql
-- Global branch:
SELECT id, legal_name, display_name, status, version, slug, created_at, updated_at
FROM organizations
ORDER BY display_name;

-- Scoped branch starts from active organizations; decision service retains authorized rows.
SELECT id, display_name, slug, status
FROM organizations
WHERE status = 'active'
ORDER BY display_name;
~~~

- Transaction/lock/rollback: SELECT only; authorization decision may consult Identity permission data. Không transaction ghi, row lock hoặc rollback.
