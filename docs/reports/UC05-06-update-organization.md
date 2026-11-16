# UC05-06 — Cập nhật thông tin tổ chức

## 1. Tóm tắt chức năng

Global manager cập nhật legal name, display name hoặc slug bằng optimistic version. Service validate input rồi UPDATE theo id và expected version, tăng version; slug partial UNIQUE ngăn trùng.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC05-06 |
| Name | Cập nhật thông tin tổ chức |
| Description | Global manager cập nhật legal name, display name hoặc slug bằng optimistic version. Service validate input rồi UPDATE theo id và expected version, tăng version; slug partial UNIQUE ngăn trùng. |
| Actors | Quản trị viên / vận hành toàn cục. |
| Priority | Must have |
| Trigger | PATCH /api/v1/identity/organizations/{id} |
| Preconditions | Đã đăng nhập, có identity.organizations.manage.global; organization tồn tại; expectedVersion hoặc rowVersion được gửi. |
| Postconditions | Thông tin được cập nhật, version tăng một và updated_at đổi. |
| Basic flow | So khớp header → validate request/version → UPDATE theo id/version → trả OrganizationDto. |
| Alternative flow | Slug có thể null để bỏ slug. |
| Exception flow | 400 nếu version thiếu hoặc input/slug không hợp lệ; 404 nếu organization không tồn tại; 409 stale version hoặc slug trùng. |
| Business rules | Tên được trim; slug chỉ chữ thường, số và dấu gạch nối; stale write không sửa row. |
| Non-functional requirements | Optimistic concurrency bằng version. |

## 3. Sequence diagram

![UC05-06 — Cập nhật thông tin tổ chức](../diagrams/sequence/by-usecase/seq-UC05-06.png)

File chỉnh sửa: [seq-UC05-06.drawio](../diagrams/sequence/by-usecase/seq-UC05-06.drawio).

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

### 5.1 Cập nhật thông tin tổ chức → PATCH /api/v1/identity/organizations/{id}

- Handler: AdminOrganizationsController.Update → PostgresOrganizationLifecycleService.UpdateAsync.
- Access: RequirePermission identity.organizations.manage.global.
- Request: { legalName, displayName, slug?, expectedVersion? | rowVersion? }.
- Response: 200 ApiResponse<OrganizationDto>.
- Lỗi: 400 ValidationError; 404 NotFound; 409 Conflict; 401/403.
- Đọc/ghi: public.organizations; UPDATE theo id/version, RETURNING DTO; lỗi version đọc lại để phân biệt missing/conflict.

~~~sql
UPDATE organizations
SET legal_name = @legal_name,
    display_name = @display_name,
    slug = @slug,
    version = version + 1,
    updated_at = now()
WHERE id = @id AND version = @expected_version
RETURNING id, legal_name, display_name, status, version, slug, created_at, updated_at;
~~~

- Transaction/lock/rollback: Conditional UPDATE chống stale write. Không có explicit application transaction; unique slug conflict hoặc version mismatch không cập nhật organization.
