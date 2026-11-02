# UC03-06 — Cấm tài khoản

## 1. Tóm tắt chức năng

Admin ban user với reason tùy chọn. Service bảo vệ self-mutation và active-owner invariant, chuyển status sang banned, clear lock fields, revoke session sau commit, ghi audit trong transaction và invalidate permission cache. Các bước sau commit không thể rollback status nếu revoke/audit ngoài transaction thất bại.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-06 |
| Name | Cấm tài khoản |
| Description | Chuyển user sang banned và thu hồi session. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/ban |
| Preconditions | Authenticated, MFA, identity.users.ban.global. |
| Postconditions | Status banned; active sessions revoked; audit lưu. |
| Basic flow | Guard self/owner → transaction update user + audit → commit → revoke sessions → invalidate cache. |
| Alternative flow | Reason có thể null. |
| Exception flow | 404 user; 409 owner invariant/self-ban policy; DB/audit failure rollback update. |
| Business rules | Ban xóa lock state; session revoke side effect; không chuyển account sang disabled. |
| Non-functional requirements | Update/audit atomic; session revoke hậu commit. |

## 3. Sequence diagram

![UC03-06 — Cấm tài khoản](../diagrams/sequence/by-usecase/seq-UC03-06.png)

File chỉnh sửa: [seq-UC03-06.drawio](../diagrams/sequence/by-usecase/seq-UC03-06.drawio).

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

### 5.1 Ban user → POST /api/v1/identity/users/{id:guid}/ban

- Handler: AdminUsersController.Ban → IUserAdminService.BanAsync.
- Access: identity.users.ban.global + PrivilegedMfa.
- Request: { reason? }.
- Response: 200 UserDto.
- Lỗi: 404 user; 409 owner invariant/self-ban guard.
- Đọc/ghi: owner guard reads organizations/memberships/grants; transaction UPDATE users status/ban_reason/lock fields/version and INSERT audit user.ban; after commit revoke sessions.

    UPDATE users SET status='banned', ban_reason=@reason, locked_until=NULL, lock_reason=NULL,
      updated_at=now(), row_version=row_version+1 WHERE id=@id;
-- Audit service writes user.ban and reason metadata to public.audit_logs in the same transaction as the update.
    UPDATE sessions SET revoked_at=@now WHERE user_id=@id AND revoked_at IS NULL;

- Transaction/lock/rollback: user update/audit share transaction; session revoke after commit; rollback before commit preserves prior state.
