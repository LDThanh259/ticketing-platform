# UC03-04 — Khóa tài khoản tạm thời

## 1. Tóm tắt chức năng

Admin đặt user vào trạng thái locked trong một khoảng thời gian dương và có thể ghi reason. Service chặn khóa user banned/disabled và bảo vệ owner invariant; mutation cùng audit chạy trong transaction. Khi trạng thái đổi, permission cache được invalidated.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-04 |
| Name | Khóa tài khoản tạm thời |
| Description | Tạm khóa user tới thời điểm tính từ durationMinutes. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/lock |
| Preconditions | Authenticated, MFA, identity.users.lock.global; durationMinutes > 0. |
| Postconditions | User status locked, locked_until/reason cập nhật; audit nếu mutation thành công. |
| Basic flow | Validate duration → transaction → owner guard → update user → audit → commit → invalidate cache. |
| Alternative flow | Không có. |
| Exception flow | 400 duration không dương; 404 user; 409 user banned/disabled hoặc owner invariant; DB/audit rollback. |
| Business rules | Không lock chính actor; không làm mất active organization owner; locked_until=now+duration. |
| Non-functional requirements | Update/audit atomic trong PostgreSQL transaction. |

## 3. Sequence diagram

![UC03-04 — Khóa tài khoản tạm thời](../diagrams/sequence/by-usecase/seq-UC03-04.png)

File chỉnh sửa: [seq-UC03-04.drawio](../diagrams/sequence/by-usecase/seq-UC03-04.drawio).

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

### public.organizations
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| legal_name, display_name | text | NOT NULL |
| status | text | NOT NULL, DEFAULT active |
| version | integer | NOT NULL, DEFAULT 1 |
| slug | text NULL | Partial UNIQUE khi khác NULL |
| created_at, updated_at | timestamptz | NOT NULL |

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

### public.roles
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| name | text | NOT NULL, UNIQUE |
| description | text NULL | Mô tả role |
| scope | text | NOT NULL, DEFAULT global; CHECK global/organization |
| is_system | boolean | NOT NULL, DEFAULT false |
| permission_version, row_version | integer | NOT NULL, DEFAULT 1 |
| created_at, updated_at | timestamptz | NOT NULL |

### public.role_permissions
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| role_id | uuid | PK ghép; FK roles(id) ON DELETE CASCADE |
| permission_id | uuid | PK ghép; FK permissions(id) ON DELETE CASCADE |
| created_at | timestamptz | NOT NULL |

### public.permissions
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| key | text | NOT NULL, UNIQUE |
| module | text | NOT NULL; index module |
| scope | text | NOT NULL, DEFAULT both; CHECK global/organization/both |
| description | text NULL | Mô tả |
| created_at, updated_at | timestamptz | NOT NULL |

### public.user_roles
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| role_id | uuid | NOT NULL; FK roles(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL là global |
| assigned_by | uuid NULL | Actor cấp role |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| Unique indexes | — | Partial unique theo (user_id, role_id) global và (user_id, role_id, org_id) organization |

### public.user_permissions
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| user_id | uuid | NOT NULL; FK users(id) ON DELETE CASCADE |
| permission_id | uuid | NOT NULL; FK permissions(id) ON DELETE CASCADE |
| org_id | uuid NULL | FK organizations(id) ON DELETE RESTRICT; NULL là global |
| effect | text | NOT NULL, DEFAULT allow; CHECK allow/deny |
| assigned_by | uuid NULL | Actor cấp quyền |
| assigned_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| Unique indexes | — | Partial unique theo (user_id, permission_id) global và (user_id, permission_id, org_id) organization |

### public.audit_logs
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| actor_user_id | uuid NULL | FK public.users(id) ON DELETE SET NULL |
| action | text | NOT NULL |
| target_type, target_id | text NULL | Loại và ID đối tượng |
| metadata_json | jsonb NULL | Metadata sự kiện |
| ip_address, user_agent | text NULL | Thông tin request |
| created_at | timestamptz | NOT NULL; index theo actor/thời gian |

## 5. Mapping hành động người dùng và database

### 5.1 Lock user → POST /api/v1/identity/users/{id:guid}/lock

- Handler: AdminUsersController.Lock → IUserAdminService.LockAsync.
- Access: identity.users.lock.global + PrivilegedMfa.
- Request: { durationMinutes, reason? }; duration phải dương.
- Response: 200 UserDto.
- Lỗi: 400 duration; 404 target thiếu; 409 banned/disabled hoặc owner invariant.
- Đọc/ghi: BEGIN; kiểm tra last active owner qua organizations/memberships/user_roles; UPDATE public.users status/locked_until/lock_reason/updated_at/row_version; INSERT audit_logs user.lock; COMMIT.

    UPDATE users SET status='locked', locked_until=@now+@duration, lock_reason=@reason,
      updated_at=now(), row_version=row_version+1 WHERE id=@id;
-- Audit service writes user.lock and metadata_json to public.audit_logs in the same transaction as the user update.

- Transaction/lock/rollback: owner guard và update chạy trong transaction; audit cùng transaction. Cache invalidation sau update; exception rollback.
