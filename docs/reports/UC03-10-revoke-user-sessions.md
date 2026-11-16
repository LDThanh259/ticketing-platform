# UC03-10 — Thu hồi toàn bộ phiên của người dùng

## 1. Tóm tắt chức năng

Admin thu hồi mọi session còn hiệu lực của target user. Service xác nhận user tồn tại, cập nhật session rows theo user_id và ghi audit user.revoke_sessions. Đây là action riêng, không đổi user status; audit call không được bao trong session store transaction chung.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC03-10 |
| Name | Thu hồi toàn bộ phiên của người dùng |
| Description | Revoke session đang hoạt động của user được chọn. |
| Actors | Admin/vận hành toàn cục. |
| Priority | Must have |
| Trigger | POST /api/v1/identity/users/{id:guid}/revoke-sessions |
| Preconditions | Authenticated, MFA, identity.users.update.global; target user tồn tại. |
| Postconditions | Session của user được revoke; audit được ghi. |
| Basic flow | Check user → update session rows → audit → trả UserDto. |
| Alternative flow | Không có session active: không có row cần đổi; thao tác vẫn trả user. |
| Exception flow | 404 user; session/audit failure theo service error. |
| Business rules | Chỉ thu hồi session, không đổi trạng thái user. |
| Non-functional requirements | Mọi session chưa revoke đều bị vô hiệu hóa. |

## 3. Sequence diagram

![UC03-10 — Thu hồi toàn bộ phiên của người dùng](../diagrams/sequence/by-usecase/seq-UC03-10.png)

File chỉnh sửa: [seq-UC03-10.drawio](../diagrams/sequence/by-usecase/seq-UC03-10.drawio).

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

### 5.1 Revoke sessions → POST /api/v1/identity/users/{id:guid}/revoke-sessions

- Handler: AdminUsersController.RevokeSessions → IUserAdminService.RevokeSessionsAsync.
- Access: identity.users.update.global + PrivilegedMfa.
- Request: target user GUID.
- Response: 200 UserDto.
- Lỗi: 404 UserNotFound; session store/audit errors theo error middleware.
- Đọc/ghi: verify public.users; UPDATE public.sessions set revoked_at cho session user chưa revoked; INSERT audit_logs user.revoke_sessions.

    UPDATE sessions SET revoked_at=@now WHERE user_id=@id AND revoked_at IS NULL;
-- Audit service writes user.revoke_sessions to public.audit_logs after revoking sessions; transaction sharing is not declared.

- Transaction/lock/rollback: SessionStore và audit là hai service calls riêng; controller/service không mở transaction chung được xác nhận.
