# Ticketing.Identity

Module định danh & phân quyền: session (cookie), đăng nhập OIDC (Keycloak), RBAC (roles/permissions toàn cục + theo org), audit log và quản trị người dùng.

## Kiến trúc

```
Api/            Controllers (Auth, Session, AdminUsers, AdminRoles, AdminOrgs, Audit, Org)
Application/    SessionService
Domain/         OrgMemberRequirement + OrgMemberHandler (policy OrgMember)
Infrastructure/ SessionStore, UserAdminService, RoleService, PermissionService,
                PermissionCache (2 lớp), RbacGuard, IdentitySeeder, BootstrapAdmin,
                CutoverStateStore, Postgres/InMemory backends, Persistence/IdentityDbContext
AuthOptions.cs  / TicketingIdentityOptions.cs / JwtOptions.cs / RateLimitOptions.cs
RequirePermissionAttribute.cs
SessionAuthenticationMiddleware.cs
```

## Xác thực (Authentication)

1. **OIDC login (Authorization Code + PKCE):**
   - `GET /auth/login?returnUrl=...` — sinh PKCE verifier/challenge, lưu vào cookie `oidc_login`, redirect sang Keycloak (`Jwt:Authority`).
   - `GET /auth/callback?code&state` — exchange code lấy token, tạo session, set cookie `ticketing_session` (HttpOnly), redirect về `returnUrl` đã validate (`Auth:AllowedReturnUrls`).
2. **Session cookie:** mọi request có cookie `ticketing_session` được `SessionAuthenticationMiddleware` xác thực → tạo `ClaimsPrincipal`.
3. **JWT bearer** (cho API client/machine): `AddJwtBearer` với issuer/audience/JWKS từ Keycloak.
4. `GET /api/v1/session` — trả trạng thái session hiện tại (guest hoặc authenticated kèm roles + permissions).
5. `POST /api/v1/session/refresh` — gia hạn session.
6. `POST /auth/logout` — thu hồi session + xoá cookie.

> Config bắt buộc: `Identity:RequireValidJwt=true` — nếu `false` host sẽ fail khi start.

## Phân quyền (Authorization)

Policies (trong `IdentityModuleExtensions`):

| Policy | Mô tả |
|---|---|
| `Customer` / `Organizer` / `Admin` | Theo role claim (`roles`) |
| `OrgMember` | User là member của org trong route (`OrgMemberRequirement`) |
| `RequirePermission` | Kiểm tra permission qua `PermissionAuthorizationHandler` |

Ví dụ dùng:
```csharp
[Authorize(Policy = "RequirePermission")]
[RequirePermission("identity.users.read.global")]
public async Task<IActionResult> List() { ... }
```

Hệ thống permission (seed mặc định) — nhóm `identity.*`:
- `identity.users.read.global`, `identity.users.update.global`, `identity.users.lock.global`, `identity.users.ban.global`
- `identity.roles.manage.global`, `identity.permissions.manage.global`, `identity.roles.manage.org`
- `identity.audit.read.global`

`PermissionCache` 2 lớp (role snapshot theo `permission_version` + user permission set có invalidation) giảm số query DB.

## Endpoints

### Auth & Session (không cần permission)
| Method | Route | Mô tả |
|---|---|---|
| GET | `/auth/login?returnUrl=` | Redirect OIDC (PKCE) |
| GET | `/auth/callback?code&state` | Callback OIDC → set session cookie |
| POST | `/auth/logout` | Đăng xuất, xoá cookie |
| GET | `/api/v1/session` | Trạng thái session (guest/authed + permissions) |
| POST | `/api/v1/session/refresh` | Refresh session |

### Admin Users (`identity.users.*`)
| Method | Route | Permission |
|---|---|---|
| GET | `/api/v1/identity/users` | `identity.users.read.global` |
| GET | `/api/v1/identity/users/{id}` | `identity.users.read.global` |
| PATCH | `/api/v1/identity/users/{id}` | `identity.users.update.global` (concurrency `expectedRowVersion`) |
| POST | `/api/v1/identity/users/{id}/lock` | `identity.users.lock.global` |
| POST | `/api/v1/identity/users/{id}/unlock` | `identity.users.lock.global` |
| POST | `/api/v1/identity/users/{id}/ban` | `identity.users.ban.global` |
| POST | `/api/v1/identity/users/{id}/unban` | `identity.users.ban.global` |
| POST | `/api/v1/identity/users/{id}/disable` | `identity.users.ban.global` |
| POST | `/api/v1/identity/users/{id}/enable` | `identity.users.ban.global` |
| POST | `/api/v1/identity/users/{id}/revoke-sessions` | `identity.users.update.global` |

### Admin RBAC (`identity.roles.manage.global` / `identity.permissions.manage.global`)
| Method | Route | Mô tả |
|---|---|---|
| GET/POST | `/api/v1/identity/roles` | Danh sách / tạo role |
| PUT/DELETE | `/api/v1/identity/roles/{id}` | Sửa / xoá role |
| GET/POST/DELETE | `/api/v1/identity/roles/{roleId}/permissions[/{permissionId}]` | Gán / gỡ permission khỏi role |
| GET/POST | `/api/v1/identity/permissions` | Danh sách / tạo permission |
| GET/POST/DELETE | `/api/v1/identity/users/{userId}/roles[/{roleId}]` | Gán role toàn cục (org=null) |
| GET/POST/DELETE | `/api/v1/identity/users/{userId}/permissions[/{permissionId}]` | Override permission toàn cục |

### Org-scoped (`identity.roles.manage.org` — KHÔNG bị bypass bởi global)
| Method | Route | Mô tả |
|---|---|---|
| GET/POST/DELETE | `/api/v1/orgs/{orgId}/members/{userId}/roles[/{roleId}]` | Role trong org |
| GET/POST/DELETE | `/api/v1/orgs/{orgId}/members/{userId}/permissions[/{permissionId}]` | Permission trong org |

### Audit
| Method | Route | Permission |
|---|---|---|
| GET | `/api/v1/identity/audit?action&actorUserId&targetType&targetId&page&pageSize` | `identity.audit.read.global` |

### Org demo (OrgMember policy)
| Method | Route | Mô tả |
|---|---|---|
| GET | `/api/org/{orgId}/resource` | Yêu cầu policy `OrgMember` |
| GET | `/api/org/{orgId}/resource-hidden` | Ẩn sự tồn tại tenant (404 nếu không phải member) |

## Rate limiting

`IdentityRateLimitMiddleware` (config `Identity:RateLimit`):
- Login: 60/phút; Callback: 30/phút (fail 5 lần → block 10 phút); Refresh: 120/phút.
- Admin: 300/phút/IP, 120/phút/user.
- Quá hạn → `429` problem+json (`BusinessErrorCodes.RateLimited`).

## CSRF

- Endpoint admin (PATCH/POST/DELETE) yêu cầu header `X-XSRF-TOKEN` khớp cookie `XSRF-TOKEN` (double-submit, do `CsrfMiddleware` toàn cục).
- Khi test bằng Swagger UI / curl: lấy cookie `XSRF-TOKEN` từ response GET trước, rồi gửi kèm header cùng giá trị.

## Bootstrap & Seeder

- `IdentityBootstrapWorker` (chỉ khi có Postgres): migrate DB, seed 7 roles + 12 permissions, bootstrap admin theo `Identity:BootstrapAdminEmail`, thực hiện cutover vô hiệu hoá session legacy (`CutoverStateStore`).
- `IdentitySeeder` / `SeedCatalog.cs` — dữ liệu seed cho dev.

## Cấu hình (appsettings)

```json
"Jwt": {
  "Authority": "http://localhost:8080/realms/ticket-dev",
  "Audience": "ticketing-api",
  "ClientId": "ticketing-spa",
  "RequireHttpsMetadata": false
},
"Auth": {
  "AllowedReturnUrls": ["http://localhost:5173", "/", "/admin/identity"],
  "CallbackPath": "/auth/callback"
},
"Identity": {
  "CacheTtlSeconds": 120,
  "RequireValidJwt": true,
  "InvalidateLegacySessionsOnStartup": true,
  "BootstrapAdminEmail": "admin1@example.com",
  "Mfa": {
    "Enabled": true,
    "RequireForPrivilegedActions": true
  },
  "RateLimit": { "...": "..." }
}
```

Set `AuthServer:NotificationServiceClientSecret` to register the confidential
`ticketing-notification-service` client. It can request `ticketing-api` and
`notification.internal.send`; without the secret, that service credential is not created.

`Identity:Mfa:Enabled` keeps account MFA available and must remain `true` outside
Development. `RequireForPrivilegedActions` separately controls whether endpoints
with the `PrivilegedMfa` policy require strong `acr`/`amr` evidence (default `true`).
Setting only the latter to `false` does not bypass authentication, permissions,
organization scope, or the login challenge for an account enrolled in 2FA.
`GET /api/v1/session` reports the effective `privilegedMfaRequired` policy separately
from the current session's actual `isMfa` evidence; clients must not invent MFA
claims or interpret disabled enforcement as strong authentication.

## Kiến trúc lưu trữ

- Có `ConnectionStrings:Postgres` → `IdentityDbContext` (Npgsql) + các service Postgres.
- Không có → InMemory store (dev/test, dữ liệu mất khi restart).
