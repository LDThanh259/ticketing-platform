# Identity — Organizations

## Chức năng

1. Organization list/detail/create/update/disable/owner restore (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:14-89`).
2. Member list/candidates/add/update/remove and org-scoped role/permission grants (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:44-135`).
3. Current user's organizations and organization references (`production/backend/src/Modules/Ticketing.Identity/Api/MyOrganizationsController.cs:10-13`; `production/backend/src/Modules/Ticketing.Identity/Api/OrganizationReferencesController.cs:12-23`).
4. Authorization scope probe and audit list (`production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:9-44`; `production/backend/src/Modules/Ticketing.Identity/Api/AuditController.cs:12-24`); profile sync is documented separately.

Organization admin routes are split between global lifecycle management and per-organization membership. Create requires legal/display names, optional slug and owner ID; update requires names/slug plus expected version; disable checks the expected version and protects the active-owner invariant. Member requests carry user ID/status, while role/permission routes bind grants to the organization in the path and check that the member belongs to that organization (`production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:43-50`; `production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:39-89`; `production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:60-135`).

## Endpoints

### Organization lifecycle — `/api/v1/identity/organizations`

| Method / path | Handler; request → response | Access, errors and writes |
|---|---|---|
| GET `/api/v1/identity/organizations` | `List`; lifecycle DTOs for global readers/managers, otherwise manageable summaries (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:14-22`). | `[Authorize]`; calls Identity decision service. Read-only. |
| GET `/api/v1/identity/organizations/{id}` | `Get`; detail (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:24-33`). | Global read/manage or org roles-manage permission; header org must match route; 403/404. |
| GET `/api/v1/identity/organizations/owner-candidates` | `OwnerCandidates`; active owner candidates (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:35-37`). | `identity.organizations.manage.global`. |
| POST `/api/v1/identity/organizations` | `Create`; body `{legalName,displayName,slug?,ownerUserId?}` → 201 `OrganizationDto` containing ID, names, status, version, slug and timestamps (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:39-45`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:47-50`). | Requires `identity.organizations.manage.global`. Production service requires an active owner and the `org_owner` role; inserts organization and owner membership/grant atomically. Duplicate slug or inactive/missing owner returns conflict/not-found. |
| POST `/api/v1/identity/organizations/{id}/owner` | `RestoreOwner`; body `{ownerUserId}` → updated organization DTO (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:47-55`). | Global manage permission. Reassigns/restores owner role to a valid active user; rejects absent/inactive account or invalid organization. |
| PATCH `/api/v1/identity/organizations/{id}` | `Update`; body `{legalName,displayName,slug?,expectedVersion?,rowVersion?}` → organization DTO with incremented version (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:57-64`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:49`). | Global manage permission. Requires current version; stale version or duplicate slug returns conflict. UPDATE names/slug/version/updated timestamp. |
| POST `/api/v1/identity/organizations/{id}/disable` | `Disable`; body `OrganizationDisableRequest` carries expected version/row version; returns changed organization DTO (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:65-89`). | Global manage permission. Checks caller's expected version and active owner invariant, then changes status and increments version; stale version/last-owner violation returns conflict. |

### Members and org grants — `/api/v1/orgs/{orgId}/members`

| Method / path | Handler; input → response | Access and mutation |
|---|---|---|
| GET `/api/v1/orgs/{orgId}/members` | `ListMembers`; member list (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:44-50`). | Route org must match request org header; view-members permission. |
| GET `/api/v1/orgs/{orgId}/members/candidates` | `ListCandidates`; candidate list (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:52-58`). | Global org manager. |
| POST `/api/v1/orgs/{orgId}/members` | `AddMember`; body `{userId,status?}` where status defaults `active` and allowed values are active/suspended/left; response `OrganizationMemberDto` (ID, org/user IDs, email/display name, status, joined/updated timestamps, row version) (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:60-66`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:43-45`). | Caller must have global org-manager permission and route org must match organization header. INSERTs membership; an existing active/suspended membership is conflict; a former `left` member may be reactivated. |
| PATCH `/api/v1/orgs/{orgId}/members/{userId}` | `UpdateMember`; body `{status,expectedRowVersion}` → member DTO (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:68-73`; DTO `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:44-45`). | Organization scoped; only allowed membership status transitions and matching row version succeed. UPDATE status/version/time; stale version or invalid status returns conflict/validation. |
| DELETE `/api/v1/orgs/{orgId}/members/{userId}` | `RemoveMember`; path org/user IDs and query `rowVersion`; no body (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:75-82`). | Requires org-manager permission and matching org scope; stale version or last-owner invariant can reject. Marks membership left/removes scoped assignments according to service rather than exposing another organization's member. |
| GET `/api/v1/orgs/{orgId}/members/{userId}/roles` | `ListMemberRoles`; role list (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:84`). | Org scoped. |
| POST `/api/v1/orgs/{orgId}/members/{userId}/roles` | `AssignMemberRole`; body `{roleId,orgId?}`; response `{orgId,userId,roleId,assigned:true}` (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:95-103`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:38`). | Requires `identity.roles.manage.org`, route/header/body org IDs must agree, and target must be a member. INSERT organization-scoped role grant; duplicate grant is handled as service conflict/idempotent result. |
| DELETE `/api/v1/orgs/{orgId}/members/{userId}/roles/{roleId}` | `RemoveMemberRole` (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:105`). | Org manager; DELETE scoped grant. |
| GET `/api/v1/orgs/{orgId}/members/{userId}/permissions` | `ListMemberPermissions` (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:115`). | Org scoped. |
| POST `/api/v1/orgs/{orgId}/members/{userId}/permissions` | `GrantMemberPermission`; body identifies permission ID, optional org ID and `effect` (`allow`/`deny`); response confirms granted permission (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:125-133`; request `production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:40`). | Requires org permission-management scope and membership; inserts a direct scoped grant/deny override. Invalid effect, mismatched org or absent permission/member returns mapped validation/not-found/forbidden. |
| DELETE `/api/v1/orgs/{orgId}/members/{userId}/permissions/{permissionId}` | `RevokeMemberPermission` (`production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:135`). | Org manager; DELETE grant. |

### Current org and reference endpoints

| Method / path | Handler; response | Access / error |
|---|---|---|
| GET `/api/v1/identity/my-organizations` | `List`; current actor's manageable organizations (`production/backend/src/Modules/Ticketing.Identity/Api/MyOrganizationsController.cs:10-13`). | Authenticated; actor derived from claims. |
| GET `/api/v1/orgs/{orgId}/roles` | List role references (`production/backend/src/Modules/Ticketing.Identity/Api/OrganizationReferencesController.cs:12,15`). | Org-scoped permission; read-only. |
| GET `/api/v1/orgs/{orgId}/permissions` | List permission references (`production/backend/src/Modules/Ticketing.Identity/Api/OrganizationReferencesController.cs:23`). | Org-scoped permission; read-only. |
| GET `/api/org/{orgId}/resource` | `OrgController` resource authorization probe (`production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:9,30`). | Auth required; returns resource if permitted. |
| GET `/api/org/{orgId}/resource-hidden` | Hidden-resource probe (`production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:44`). | Hides unauthorized/foreign resource as not-found per handler. |
| GET `/api/v1/identity/audit` | `AuditController` audit list (`production/backend/src/Modules/Ticketing.Identity/Api/AuditController.cs:12,24`). | Admin permission; read-only audit query. |

## Luồng và schema

AdminOrganizationsController resolve actor/global permission rồi gọi IOrganizationLifecycleService; AdminOrgsController kiểm tra route/header org scope rồi delegate membership/RBAC changes (AdminOrganizationsController.cs:12-21; AdminOrgsController.cs:24-41,60-135). PostgreSQL lifecycle implementation ghi trực tiếp organizations/membership/RBAC rows; create-with-owner có transaction; update có WHERE version=@version để từ chối stale write (OrganizationLifecycleService.cs:157,304). In-memory implementation dùng cho test không đại diện production storage.

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **organizations** | Id UUID; LegalName, DisplayName text NOT NULL; Status text default active; Version integer default 1; Slug text?; CreatedAt, UpdatedAt timestamptz | PK Id; partial unique Slug khi non-null; không khai báo FK/check tại mapping (IdentityDbContext.cs:84-99). |
| **organization_members** | Id, OrgId, UserId UUID; Status text default active; JoinedAt, UpdatedAt timestamptz; RowVersion integer default 1 | PK Id; unique (OrgId,UserId); FK Organization/User CASCADE; status check active/suspended/left (IdentityDbContext.cs:100-113). |
| **audit_logs** | Id UUID; ActorUserId UUID?; Action text; TargetType text?; TargetId UUID?; MetadataJson jsonb?; IpAddress, UserAgent text?; CreatedAt timestamptz | PK Id; ActorUserId FK SET NULL; indexes (ActorUserId), CreatedAt (IdentityDbContext.cs:203-219). |
| **user_roles/user_permissions** | Cột cụ thể gồm Id, UserId, RoleId/PermissionId UUID; OrgId/AssignedBy UUID?; AssignedAt timestamptz; RowVersion integer; `Effect` text trên user_permissions | Partial unique/FK; chi tiết và check `Effect ∈ allow/deny` tại [Users and RBAC](users-rbac.md) (IdentityDbContext.cs:161-200). |

`organization_members` nối organization với user. Grant theo organization là các dòng riêng trong RBAC, không phải cột trên bảng membership. ID Catalog/Admission là tham chiếu liên module.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    ORGANIZATIONS ||--o{ ORGANIZATION_MEMBERS : org_id
    USERS ||--o{ ORGANIZATION_MEMBERS : user_id
    USERS o|--o{ AUDIT_LOGS : actor_user_id_set_null
    ORGANIZATIONS {
        uuid id PK
        string legal_name
        string display_name
        string status
        int version
    }
    ORGANIZATION_MEMBERS {
        uuid id PK
        uuid org_id FK
        uuid user_id FK
        string status
        int row_version
    }
    AUDIT_LOGS {
        uuid id PK
        uuid actor_user_id FK
        string action
        string target_type
        jsonb metadata
    }
```

Đây là các FK vật lý nội bộ. Cấp role/permission theo tổ chức được lưu ở các grant tables riêng, không đặt thành cột trên organization_members; xem sơ đồ [Users and RBAC](users-rbac.md).

### Diễn biến schema qua migrations

Migrations nằm trong production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có organization store. **Sau:** tạo organizations với slug nullable và partial unique cho slug khác null; cùng migration tạo base users/sessions (20260815095951_InitialIdentitySchema.cs:14-101). |
| Membership và audit | **Trước:** organization không có thành viên hoặc audit log. **Sau:** tạo organization_members với unique (OrgId,UserId), FK org/user và status check; tạo audit_logs với actor FK SET NULL và actor/time indexes (20260816055612_AddIdentityRbacSchema.cs:87-129,142-296). |
| Cutover metadata | **Trước:** chưa có trạng thái chuyển đổi store. **Sau:** tạo cutover_state; đây là metadata vận hành, không phải dữ liệu nghiệp vụ tổ chức (20260816070000_AddCutoverState.cs:16-37). |

### Thay đổi dữ liệu từ API

| Luồng | Bảng/cột ghi | Nguồn giá trị và điều kiện |
|---|---|---|
| Tạo tổ chức kèm owner | INSERT organizations, organization_members, audit_logs | Request legal/display name và slug; owner/actor từ authenticated identity; ghi trong transaction lifecycle (OrganizationLifecycleService.cs:157). |
| Cập nhật/tắt tổ chức | UPDATE profile/status, Version, UpdatedAt; audit row | Request có expected/current version; WHERE version khớp mới thay đổi, stale write trả conflict (OrganizationLifecycleService.cs:304). |
| Thêm/suspend/remove member và cấp grant | INSERT/UPDATE membership hoặc user_roles/user_permissions; audit | OrgId từ route/header đã validate; user/role/permission từ request; actor từ context (AdminOrgsController.cs:60-135). |
| List/audit/reference | SELECT | Không ghi DB. |

Transaction được xác nhận cho create-with-owner; không áp đặt cùng kết luận cho mọi update/member operation nếu service path không chỉ rõ transaction. External side effect của các routes này không được thấy trực tiếp trong controller.

## Thay đổi / transaction / side effect

Organization create inserts organization and owner membership/grant atomically; update changes legal/display name, slug, version and updated time; disable changes status/version after the active-owner guard; restore-owner changes the owner assignment. Member add inserts or reactivates membership, update changes status/row version, remove marks left and cleans scoped assignments; role/permission endpoints INSERT/DELETE join/grant rows. Controllers pass actor ID to services for audit (`production/backend/src/Modules/Ticketing.Identity/Infrastructure/OrganizationLifecycleService.cs:152-154,304`; `production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:60-73`). Lifecycle service accepts audit service; whether audit shares the transaction depends on concrete path. No external provider call is visible.

## Chưa rõ

Exact member request fields and service-specific failure codes are delegated to service contracts. `OrgController` probe endpoints appear ancillary; their business purpose beyond authorization behavior is not established by names alone. CLR types are shown above; unspecified provider SQL types are inferred by EF/Npgsql and can be confirmed in the migration snapshot.


