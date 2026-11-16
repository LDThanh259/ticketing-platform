# UC14-06 — Tra cứu nhân viên thuộc tổ chức

## 1. Tóm tắt chức năng

Quản trị viên Admission lấy danh sách nhân viên active của organization hiện hành để chọn người phân công. API kiểm tra MFA và permission, sau đó gọi Identity staff directory. Identity join organization_members với users, loại membership left trong truy vấn và tiếp tục chỉ giữ status active trước khi ánh xạ userId, email, displayName. Đây là truy vấn chỉ đọc; các membership suspended không được trả về.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-06 |
| UC Name | Tra cứu nhân viên thuộc tổ chức |
| Description | Liệt kê user có membership active trong organization context. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | GET /api/admission/internal/organizations/members |
| Pre-Condition(s) | Đăng nhập, MFA, X-Organization-Id hợp lệ và có admission.assignment.manage. |
| Post-Condition(s) | Trả danh sách active members; không đổi dữ liệu. |
| Basic Flow | 1. Client gọi endpoint trong organization context.<br>2. API xác thực permission.<br>3. Identity đọc membership và email/display name từ users.<br>4. Directory lọc status active và trả items. |
| Alternative Flow | Không có thành viên active: trả items rỗng. |
| Exception Flow | 401/403 nếu không đủ điều kiện authorization; lỗi Identity DB trả lỗi hệ thống. |
| Business Rule(s) | - Chỉ trả membership status active.<br>- Membership left bị loại trong SQL; suspended vẫn được đọc nhưng bị loại ở bước lọc active.<br>- Response không trả membership ID hoặc role/permission. |
| Non-Functional Requirement | SQL sắp theo display_name rồi email; SELECT only, không transaction ghi/lock. |

## 3. Sequence diagram

![UC14-06 — Tra cứu nhân viên thuộc tổ chức](../diagrams/sequence/by-usecase/seq-UC14-06.png)

File chỉnh sửa: [seq-UC14-06.drawio](../diagrams/sequence/by-usecase/seq-UC14-06.drawio).

## 4. Bảng dữ liệu liên quan

Truy vấn raw SQL chỉ đọc các cột nêu dưới đây.

### public.organization_members

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| id | uuid | ID membership | PK |
| org_id | uuid | Organization | NOT NULL; FK → organizations.id, CASCADE |
| user_id | uuid | User thành viên | NOT NULL; FK → users.id, CASCADE |
| status | text | active/suspended/left | NOT NULL; check constraint giới hạn các giá trị |
| joined_at | timestamptz | Ngày tham gia | NOT NULL |
| updated_at | timestamptz | Cập nhật gần nhất | NOT NULL |
| row_version | integer | Phiên bản concurrency | NOT NULL; mặc định 1 |

Unique (org_id, user_id); index user_id.

### public.users — cột được đọc

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| id | uuid | ID user, dùng join | PK |
| email | text | Email trả về | Có thể NULL |
| display_name | text | Tên hiển thị trả về | Có thể NULL |

Các độ dài PostgreSQL của email/display_name không được cấu hình tại truy vấn này; **Cần xác nhận** migration nếu cần đặc tả giới hạn.

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê nhân viên active → GET /api/admission/internal/organizations/members

- Handler: AdmissionEndpoints.ListOrganizationStaffAsync.
- Access: PrivilegedMfa; admission.assignment.manage; organization lấy từ X-Organization-Id.
- Request: không query/body.
- SQL Identity tương đương:

    SELECT m.id, m.org_id, m.user_id, u.email, u.display_name,
           m.status, m.joined_at, m.updated_at, m.row_version
    FROM organization_members m
    JOIN users u ON u.id = m.user_id
    WHERE m.org_id = @org AND (@include_left OR m.status <> 'left')
    ORDER BY u.display_name, u.email

- Sau SQL, directory chỉ giữ status=active; response 200: { items: [{ userId, email, displayName }] }.
- Transaction/lock/rollback: SELECT only, không lock hay ghi DB; lỗi không tạo side effect.
