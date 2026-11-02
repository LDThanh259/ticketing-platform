# UC03-08 — Vô hiệu hóa tài khoản

## 1. Tóm tắt chức năng

Admin vô hiệu hóa user, xóa lock state, revoke toàn bộ session sau commit và ghi audit. Service chặn self-disable và khóa organization cần thiết để bảo đảm organization vẫn còn active owner; mutation user và audit cùng transaction.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-08 |
| Name | Vô hiệu hóa tài khoản |
| Description | Đặt status disabled và chấm dứt session user. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/disable |
| Preconditions | Authenticated, MFA, identity.users.ban.global. |
| Postconditions | User disabled; lock fields cleared; sessions revoked; audit stored. |
| Basic flow | Check self/owner invariant → update+audit transaction → commit → revoke sessions/cache invalidate. |
| Alternative flow | Reason optional. |
| Exception flow | 404 user; 409 last active owner/self-mutation; DB/audit rollback. |
| Business rules | Không disable user nếu vi phạm owner invariant; revoke session sau commit. |
| Non-functional requirements | Session side effect tách khỏi transaction user/audit. |

## 3. Sequence diagram

![UC03-08 — Vô hiệu hóa tài khoản](../diagrams/sequence/by-usecase/seq-UC03-08.png)

File chỉnh sửa: [seq-UC03-08.drawio](../diagrams/sequence/by-usecase/seq-UC03-08.drawio).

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

### public.sessions
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| id_hash | text | NOT NULL, UNIQUE; hash session id |
| user_id, guest_id | uuid NULL | CHECK yêu cầu đúng một owner |
| external_subject | text NULL | Subject từ provider |
| auth_strength | text | NOT NULL, DEFAULT oidc |
| access_token_encrypted, refresh_token_encrypted, id_token_encrypted | text NULL | Token được mã hóa |
| csrf_token_hash | text NULL | Hash CSRF token |
| expires_at | timestamptz | NOT NULL |
| revoked_at | timestamptz NULL | NULL khi chưa thu hồi |
| last_seen_at, created_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| Index | — | Unique id_hash; partial indexes phục vụ session active và user |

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

### 5.1 Disable → POST /api/v1/identity/users/{id:guid}/disable

- Handler: AdminUsersController.Disable → IUserAdminService.DisableAsync.
- Access: identity.users.ban.global + PrivilegedMfa.
- Request: { reason? }.
- Response: 200 UserDto.
- Lỗi: 404 user; 409 owner invariant/self mutation.
- Đọc/ghi: lock/check owner qua org/membership/grants; UPDATE users status disabled, clear lock_until/lock_reason, bump row_version; INSERT audit user.disable; after commit UPDATE sessions.revoked_at.

    UPDATE users SET status='disabled', locked_until=NULL, lock_reason=NULL,
      updated_at=now(), row_version=row_version+1 WHERE id=@id;
-- Audit service writes user.disable and reason metadata to public.audit_logs in the same transaction as the update.
    UPDATE sessions SET revoked_at=@now WHERE user_id=@id AND revoked_at IS NULL;

- Transaction/lock/rollback: owner guard, user update and audit share transaction; session revocation happens after commit.
