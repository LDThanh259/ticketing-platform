# UC03-02 — Xem chi tiết người dùng

## 1. Tóm tắt chức năng

Admin toàn cục tra một user theo GUID. Service đọc public.users theo ID và map UserDto. User không tồn tại trả UserNotFound; truy vấn không sửa dữ liệu.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-02 |
| Name | Xem chi tiết người dùng |
| Description | Lấy metadata quản trị của một user. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | GET /api/v1/identity/users/{id:guid} |
| Preconditions | Authenticated, MFA đặc quyền, quyền identity.users.read.global. |
| Postconditions | Trả UserDto hoặc 404; DB không đổi. |
| Basic flow | Kiểm tra quyền → SELECT theo ID → map DTO → response. |
| Alternative flow | User thiếu: 404 UserNotFound. |
| Exception flow | 401/403; DB lỗi theo handler chung. |
| Business rules | Response không chứa password hash/token. |
| Non-functional requirements | SELECT only, không DML/lock. |

## 3. Sequence diagram

![UC03-02 — Xem chi tiết người dùng](../diagrams/sequence/by-usecase/seq-UC03-02.png)

File chỉnh sửa: [seq-UC03-02.drawio](../diagrams/sequence/by-usecase/seq-UC03-02.drawio).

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

### 5.1 Đọc user → GET /api/v1/identity/users/{id:guid}

- Handler: AdminUsersController.Get → IUserAdminService.GetAsync.
- Access: identity.users.read.global + PrivilegedMfa.
- Request: route id GUID.
- Response: 200 UserDto; user absent: 404 UserNotFound.
- Đọc: SELECT DTO columns FROM public.users WHERE id=@id LIMIT 1.

    SELECT id, external_subject, email, display_name, status, security_stamp, locked_until,
           lock_reason, ban_reason, failed_login_count, last_failed_login_at, last_login_at,
           row_version, created_at, updated_at
    FROM users WHERE id=@id LIMIT 1;

- Transaction/lock/rollback: SELECT only; không transaction ghi, lock hoặc rollback.
