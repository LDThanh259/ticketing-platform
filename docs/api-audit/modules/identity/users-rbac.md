# Identity — Users and RBAC

## Chức năng

1. Admin user search/detail, profile update, lock/ban/disable/session revocation (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:33-118`).
2. Global roles/permissions CRUD and role-permission assignment (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:44-113`).
3. User role and permission grants at global/org scope (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:116-161`; organization-scoped routes in [Identity — Organizations](organizations.md)).
4. Replaying identity profile synchronization (`production/backend/src/Modules/Ticketing.Identity/Api/AdminProfileSyncController.cs:32-57`).

Các DTO chính: user update nhận `displayName`, email và `expectedRowVersion`; lock nhận thời lượng phút (mặc định 15) và lý do; ban/disable nhận lý do. Role có tên/mô tả/scope/system flag; permission có key/module/scope/mô tả. Gán role nhận role ID và organization ID tùy chọn; gán permission nhận permission ID, organization tùy chọn và effect `allow` hoặc `deny`. Response DTO cho user/role/permission trả metadata quản trị và row/version, không trả password hash/token (`production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:5-42`).

## Endpoints

### Users

Base `/api/v1/identity/users`, `production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:21`.

| Method / path | Handler; input → response | Permission/error and mutation |
|---|---|---|
| GET `/api/v1/identity/users` | `List`; no body; response envelope chứa danh sách `UserDto`: ID, external subject, email/display name, status, lock/ban reason, failed login count, last login, timestamps và row version (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:33-39`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:29-32`). | Permission `identity.users.read.global`; service read. |
| GET `/api/v1/identity/users/{id}` | `Get`; path user ID, không body; trả một `UserDto` với cùng trường quản trị ở trên (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:41-49`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:29-32`). | Cùng permission; 404 `UserNotFound`. |
| PATCH `/api/v1/identity/users/{id}` | `Update`; body `{displayName?,email?,expectedRowVersion}` → updated user DTO (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:51-57`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:34`). | Admin permission; row-version mismatch trả conflict; service cho phép cập nhật profile/email và status fields theo policy. |
| POST `/api/v1/identity/users/{id}/lock` | `Lock`; body `{durationMinutes?,reason?}`, duration mặc định 15 phút; trả user result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:59-70`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:36`). | Admin permission; cập nhật lock-until/reason/status, validation nếu duration không hợp lệ. |
| POST `/api/v1/identity/users/{id}/unlock` | `Unlock`; ID → user result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:72-78`). | Admin permission; clears lock. |
| POST `/api/v1/identity/users/{id}/ban` | `Ban`; body `{reason?}`; trả user result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:80-86`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:42`). | Admin permission; updates user status/ban reason. |
| POST `/api/v1/identity/users/{id}/unban` | `Unban`; ID → result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:88-94`). | Admin permission; unban state update. |
| POST `/api/v1/identity/users/{id}/disable` | `Disable`; body `{reason?}`; trả user result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:96-102`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:42`). | Admin permission; changes status to disabled, but service rejects if this would remove the last active organization owner. |
| POST `/api/v1/identity/users/{id}/enable` | `Enable`; ID → result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:104-110`). | Admin permission; reactivates user. |
| POST `/api/v1/identity/users/{id}/revoke-sessions` | `RevokeSessions`; ID → user DTO (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:112-118`). | Admin permission; revokes user sessions/tokens. |

### Roles and permissions

Base `/api/v1/identity`, `production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:21`.

| Method / path | Handler; input → response | Permission/error and mutation |
|---|---|---|
| GET `/api/v1/identity/roles` | `ListRoles`; role list (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:44-49`). | Admin RBAC read permission. |
| POST `/api/v1/identity/roles` | `CreateRole`; body `{name,description?,scope?,isSystem?}`; scope defaults `global`, `isSystem` defaults false; returns `RoleDto` with ID/scope/permission version/row version/timestamps (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:52-57`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:5-7,23`). | `identity.roles.manage.global`; inserts role; invalid scope/name or duplicate role name returns mapped validation/conflict. |
| PUT `/api/v1/identity/roles/{id}` | `UpdateRole`; body `{name,description?,expectedRowVersion}` → updated role DTO (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:60-65`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:25`). | Global role manage; stale row version returns conflict; UPDATE name/description/version/time, while system role protection is enforced by service. |
| DELETE `/api/v1/identity/roles/{id}` | `DeleteRole`; ID → `{deleted:true}` (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:68-73`). | RBAC manage; deletes role or service returns conflict. |
| GET `/api/v1/identity/permissions` | permission catalog (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:76-81`). | RBAC read. |
| POST `/api/v1/identity/permissions` | `CreatePermission`; body `{key,module,scope?,description?}`; scope defaults `both`; returns permission ID/key/module/scope/description/timestamps (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:84-89`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:9-11,27`). | `identity.permissions.manage.global`; inserts permission catalog entry; duplicate key or unsupported scope returns validation/conflict. |
| GET `/api/v1/identity/roles/{roleId}/permissions` | list permission keys (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:92-97`). | RBAC read. |
| POST `/api/v1/identity/roles/{roleId}/permissions` | Body identifies a permission ID; success returns updated role permission assignment (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:100-105`). | RBAC manage; INSERT `role_permissions` join, increments permission version so authorization caches can detect change. |
| DELETE `/api/v1/identity/roles/{roleId}/permissions/{permissionId}` | remove role grant (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:108-113`). | RBAC manage; DELETE join row. |
| GET `/api/v1/identity/users/{userId}/roles` | global user role list (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:116-122`). | RBAC read. |
| POST `/api/v1/identity/users/{userId}/roles` | Body `{roleId,orgId?}`; omitted `orgId` assigns global scope, specified ID assigns organization scope; response confirms user/role/scope (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:125-132`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:38`). | RBAC manage; INSERT user-role grant after validating role scope and organization. Unique scoped assignment prevents duplicates. |
| DELETE `/api/v1/identity/users/{userId}/roles/{roleId}` | revoke user role (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:135-140`). | RBAC manage; DELETE grant. |
| GET `/api/v1/identity/users/{userId}/permissions` | user permission overrides (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:143-148`). | RBAC read. |
| POST `/api/v1/identity/users/{userId}/permissions` | Body `{permissionId,orgId?,effect?}`; effect defaults `allow`, may be `deny`; response confirms direct override (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:151-159`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:40`). | RBAC manage; INSERT scoped user-permission override. Invalid effect/scope or duplicate grant returns mapped error. |
| DELETE `/api/v1/identity/users/{userId}/permissions/{permissionId}` | revoke direct grant (`production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:161`). | RBAC manage; DELETE direct grant. |

Organization-scoped membership/role/permission grants are in [Identity — Organizations](organizations.md), not repeated here.

### Profile sync

| Method / path | Handler; input → response | Permission/error and mutation |
|---|---|---|
| POST `/api/v1/identity/users/profile-sync/replay` | `Replay`; request identifies failed sync/replay scope → result (`production/backend/src/Modules/Ticketing.Identity/Api/AdminProfileSyncController.cs:32,57`). | Permission/admin policy on controller; replays profile sync; exact response is service result. |

## Luồng và schema

Controllers xác thực/authorize, lấy actor rồi gọi IUserAdminService hoặc role/permission services. Application service kiểm tra state/version, cập nhật EF entity và trả DTO; role permission thay đổi làm tăng PermissionVersion để cache quyền bị vô hiệu hóa (AdminUsersController.cs:27-38; AdminRolesController.cs:44-161). Các bảng dưới đây thuộc IdentityDbContext; public.users/session/org schema chi tiết tại [Accounts and sessions](account-session.md) và [Organizations](organizations.md).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **roles** | Id UUID; Name text; Description text?; Scope text default global; IsSystem bool default false; PermissionVersion, RowVersion integer default 1; CreatedAt, UpdatedAt timestamptz | PK Id; unique Name; check Scope ∈ global/organization; index Scope (IdentityDbContext.cs:115-131). |
| **permissions** | Id UUID; Key text; Module text; Scope text default both; Description text?; CreatedAt, UpdatedAt timestamptz | PK Id; unique Key; check Scope ∈ global/organization/both; indexes Module (IdentityDbContext.cs:132-148). |
| **role_permissions** | RoleId, PermissionId UUID; CreatedAt timestamptz | PK composite; FK tới roles/permissions ON DELETE CASCADE; (IdentityDbContext.cs:150-159). |
| **user_roles** | Id, UserId, RoleId UUID; OrgId UUID?; AssignedBy UUID?; AssignedAt timestamptz; RowVersion integer default 1 | PK Id; FK tới users/roles ON DELETE CASCADE, OrgId→organizations RESTRICT; partial unique tách global (OrgId null) và org grant (OrgId non-null) (IdentityDbContext.cs:161-179). |
| **user_permissions** | Id, UserId, PermissionId UUID; OrgId UUID?; Effect text default allow; AssignedBy UUID?; AssignedAt timestamptz; RowVersion integer default 1 | PK Id; FK user/permission CASCADE, OrgId→organizations RESTRICT; check Effect ∈ allow/deny; partial unique tách global và org grant (IdentityDbContext.cs:181-200). |
| **users** | Profile, account status, failed-login/security/lock/ban fields và RowVersion | Đây là `public.users`; toàn bộ cột xem [Accounts and sessions](account-session.md). RBAC grant dùng UserId làm FK (IdentityDbContext.cs:30-50). |

Mô hình quan hệ: roles ↔ permissions qua role_permissions; users ↔ roles qua user_roles; users ↔ permissions trực tiếp qua user_permissions; OrgId làm scope của grant. User/organization records là bảng riêng trong cùng context và được tham chiếu bởi FK theo mapping.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    ROLES ||--o{ ROLE_PERMISSIONS : role_id
    PERMISSIONS ||--o{ ROLE_PERMISSIONS : permission_id
    USERS ||--o{ USER_ROLES : user_id
    ROLES ||--o{ USER_ROLES : role_id
    USERS ||--o{ USER_PERMISSIONS : user_id
    PERMISSIONS ||--o{ USER_PERMISSIONS : permission_id
    USERS {
        uuid id PK
        string email
        string status
        int row_version
    }
    ROLES {
        uuid id PK
        string name
        string scope
        int permission_version
    }
    PERMISSIONS {
        uuid id PK
        string key UK
        string module
        string scope
    }
    ROLE_PERMISSIONS {
        uuid role_id PK
        uuid permission_id PK
    }
    USER_ROLES {
        uuid id PK
        uuid user_id FK
        uuid role_id FK
        uuid org_id
    }
    USER_PERMISSIONS {
        uuid id PK
        uuid user_id FK
        uuid permission_id FK
        uuid org_id
        string effect
    }
```

Các mũi tên là FK trong IdentityDbContext. `org_id` xác định grant áp dụng toàn cục hay trong một tổ chức; partial unique indexes giữ hai loại grant không đụng nhau. Cột user/profile đầy đủ nằm ở [Accounts and sessions](account-session.md), cột tổ chức ở [Organizations](organizations.md).

### Diễn biến schema qua migrations

Migrations nằm trong production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo identity store | **Trước:** chưa có bảng danh tính ứng dụng. **Sau:** tạo users, sessions, organizations; khóa và index cho external subject/session hash/expiry/slug (20260815095951_InitialIdentitySchema.cs:14-101). |
| Account security/RBAC | **Trước:** user thiếu trường security/lock/ban/login version; không có grant/audit/member tables. **Sau:** thêm normalized email, ban/lock reason, failed-login counters/timestamps, row versions; tạo audit_logs, organization_members, roles, permissions, user_roles, user_permissions, role_permissions (20260816055612_AddIdentityRbacSchema.cs:15-82,87-296). |
| Cutover state | **Trước:** chưa lưu trạng thái chuyển đổi identity store. **Sau:** tạo `cutover_state` để theo dõi tiến trình cutover (20260816070000_AddCutoverState.cs:16-37). |

### Thay đổi dữ liệu từ API

| Luồng | Bảng/cột ghi | Giá trị/điều kiện |
|---|---|---|
| Tạo/cập nhật user | INSERT/UPDATE public.users profile/status/security/version fields; đồng bộ auth.users chỉ theo service flow tương ứng | DTO và trạng thái từ request; actor/time từ server; kiểm tra optimistic version trước update (AdminUsersController.cs:27-38; service implementation cited in endpoint table). |
| Gán role/permission | INSERT/DELETE hoặc revoke grant rows trong user_roles/user_permissions; cập nhật PermissionVersion | Role/permission/scope/org từ request sau validation; assigned-by từ actor; permission cache invalidated by version increment (AdminRolesController.cs:44-161). |
| Sửa role/permission catalog | INSERT/UPDATE roles, permissions, role_permissions | Keys/scope từ request; uniqueness/foreign keys chặn trùng hoặc orphan grant (AdminRolesController.cs:44-161). |
| GET/list | SELECT | Không ghi DB. |

Transaction boundary phụ thuộc service repository. Controller cho thấy service dispatch và kết quả; nếu service không mở transaction chung thì không suy luận atomicity giữa grant rows và cache invalidation.

## Thay đổi / transaction / side effect

Reads are SELECT. User update/lock/unlock/ban/unban/disable/enable update status/profile/security fields; revoke-sessions revokes sessions. RBAC writes insert/update/delete role/permission rows and their join/grant rows. Organization owner guard prevents disabling the last active owner (`production/backend/src/Modules/Ticketing.Identity/Infrastructure/OrganizationLifecycleService.cs:152-154`). User controller passes actor ID and typed fields such as lock duration/reason, ban reason, disable reason (`production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:51-118`; service contracts `production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserAdminService.cs:19-25`). Audit behavior is service-specific; transaction boundaries are not declared by these controllers. Session revocation is the side effect on separate session rows. No email/provider call is visible here.

## Chưa rõ

The precise per-action request DTO fields and failure codes are delegated to service methods; the generated persistence snapshot is the schema authority. This report does not claim each admin mutation writes an audit record unless that call is explicit in the service.


