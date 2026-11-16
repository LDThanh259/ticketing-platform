# UC03-01 — Tra cứu danh sách người dùng

## 1. Tóm tắt chức năng

Quản trị viên toàn cục xem danh sách user ứng dụng, sắp theo thời điểm tạo. Endpoint yêu cầu MFA đặc quyền và quyền identity.users.read.global. Service đọc public.users và trả UserDto; đây là SELECT only, không có transaction ghi hay lock.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-01 |
| Name | Tra cứu danh sách người dùng |
| Description | Trả danh sách user với trạng thái và metadata quản trị. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/users |
| Preconditions | Authenticated, PrivilegedMfa, có identity.users.read.global. |
| Postconditions | UserDto list được trả; DB không đổi. |
| Basic flow | Authorization → SELECT users order by created_at → map DTO → 200. |
| Alternative flow | Không có user: trả list rỗng. |
| Exception flow | 401/403 authorization; DB error theo handler chung. |
| Business rules | Chỉ global reader; API không trả credential/password hash. |
| Non-functional requirements | SELECT only; không DML để rollback. |

## 3. Sequence diagram

![UC03-01 — Tra cứu danh sách người dùng](../diagrams/sequence/by-usecase/seq-UC03-01.png)

File chỉnh sửa: [seq-UC03-01.drawio](../diagrams/sequence/by-usecase/seq-UC03-01.drawio).

## 4. Bảng dữ liệu liên quan

### public.users
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| external_subject | text | NOT NULL, UNIQUE |
| email, display_name | text NULL | Hồ sơ người dùng |
| status | text | NOT NULL, DEFAULT active; CHECK active/locked/banned/disabled/pending |
| security_stamp | text NULL | Stamp bảo mật mirror |
| locked_until | timestamptz NULL | Hạn khóa |
| lock_reason, ban_reason | text NULL | Lý do khóa/cấm |
| failed_login_count | integer | NOT NULL, DEFAULT 0 |
| last_failed_login_at, last_login_at | timestamptz NULL | Thời điểm đăng nhập |
| row_version | integer | NOT NULL, DEFAULT 1 |
| created_at, updated_at | timestamptz | NOT NULL; updated_at DEFAULT now() |

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê user → GET /api/v1/identity/users

- Handler: AdminUsersController.List → IUserAdminService.ListAsync.
- Access: RequirePermission + PrivilegedMfa; identity.users.read.global.
- Request: không body/query.
- Response: 200 list UserDto.
- Lỗi: 401/403.
- Đọc: SELECT DTO fields từ public.users, ORDER BY created_at.

    SELECT id, external_subject, email, display_name, status, security_stamp, locked_until,
           lock_reason, ban_reason, failed_login_count, last_failed_login_at, last_login_at,
           row_version, created_at, updated_at
    FROM users ORDER BY created_at;

- Transaction/lock/rollback: SELECT only, không transaction ghi, lock hay rollback.
