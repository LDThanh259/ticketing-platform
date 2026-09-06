# Identity — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ. Dependency chung: Core, Infrastructure, Keycloak; Catalog, Media, Notification, Booking và Admission sử dụng danh tính/quyền.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Identity"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [SessionController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [OrgController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AuthController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AuditController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AuditController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AdminUsersController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AdminRolesController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AdminOrgsController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [IdentityModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AuthorizationDecisionService.cs](../../production/backend/src/Modules/Ticketing.Identity/Infrastructure/AuthorizationDecisionService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [audit_logs](../00-tong-quan/schema-du-lieu-production.md#table-audit_logs) | AuditLogEntity | Id | ActorUserId; CreatedAt; ActorUserId → UserEntity |
| [organizations](../00-tong-quan/schema-du-lieu-production.md#table-organizations) | OrganizationEntity | Id | Slug UNIQUE PARTIAL |
| [organization_members](../00-tong-quan/schema-du-lieu-production.md#table-organization_members) | OrganizationMemberEntity | Id | UserId; OrgId, UserId UNIQUE; organization_members_status_chk; OrgId → OrganizationEntity ON DELETE CASCADE; UserId → UserEntity ON DELETE CASCADE |
| [outbox_events](../00-tong-quan/schema-du-lieu-production.md#table-outbox_events) | OutboxEventEntity | Id | Status, CreatedAt; outbox_events_status_chk |
| [permissions](../00-tong-quan/schema-du-lieu-production.md#table-permissions) | PermissionEntity | Id | Key UNIQUE; Module; permissions_scope_chk |
| [roles](../00-tong-quan/schema-du-lieu-production.md#table-roles) | RoleEntity | Id | Name UNIQUE; Scope; roles_scope_chk |
| [role_permissions](../00-tong-quan/schema-du-lieu-production.md#table-role_permissions) | RolePermissionEntity | RoleId, PermissionId | PermissionId; PermissionId → PermissionEntity ON DELETE CASCADE; RoleId → RoleEntity ON DELETE CASCADE |
| [sessions](../00-tong-quan/schema-du-lieu-production.md#table-sessions) | SessionEntity | Id | ExpiresAt PARTIAL; IdHash UNIQUE; UserId PARTIAL; sessions_owner_chk |
| [users](../00-tong-quan/schema-du-lieu-production.md#table-users) | UserEntity | Id | ExternalSubject UNIQUE; users_status_chk |
| [user_permissions](../00-tong-quan/schema-du-lieu-production.md#table-user_permissions) | UserPermissionEntity | Id | OrgId; PermissionId; UserId, PermissionId UNIQUE PARTIAL; UserId, PermissionId, OrgId UNIQUE PARTIAL; user_permissions_effect_chk; OrgId → OrganizationEntity ON DELETE RESTRICT; PermissionId → PermissionEntity ON DELETE CASCADE; UserId → UserEntity ON DELETE CASCADE |
| [user_roles](../00-tong-quan/schema-du-lieu-production.md#table-user_roles) | UserRoleEntity | Id | OrgId; RoleId; UserId, RoleId UNIQUE PARTIAL; UserId, RoleId, OrgId UNIQUE PARTIAL; OrgId → OrganizationEntity ON DELETE RESTRICT; RoleId → RoleEntity ON DELETE CASCADE; UserId → UserEntity ON DELETE CASCADE |

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: Core, Infrastructure, Keycloak; Catalog, Media, Notification, Booking và Admission sử dụng danh tính/quyền.
- Biến môi trường/cấu hình: Keycloak__Authority, Keycloak__ClientId, Keycloak__ClientSecret, Keycloak__RedirectUri, Keycloak__PostLogoutRedirectUri, ConnectionStrings__Default, Redis__ConnectionString.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="IDENTITY-001"></a>
## IDENTITY-001 — Lấy hoặc tạo phiên khách

### Ví dụ contract tĩnh

Request GET /api/v1/session: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/session |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [SessionController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:31) — `public async Task<IActionResult> GetSession()` |
| Chữ ký | `public async Task<IActionResult> GetSession()` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc cookie và GetSessionAsync.
2. Session không hợp lệ tạo guest và append cookie.
3. Tính principal/permission effective.
4. Trả payload phân biệt guest/oidc.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Không có session hợp lệ thì tạo guest; payload OIDC chứa subject,userName,roles,permissions,expiresAt; guest không có quyền; không trả token.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `Cookies.TryGetValue`, `_sessionService.GetSessionAsync`, `_sessionService.CreateGuestSessionAsync`, `_logger.LogInformation`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-002"></a>
## IDENTITY-002 — Làm mới phiên

### Ví dụ contract tĩnh

Request POST /api/v1/session/refresh:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/session/refresh |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [SessionController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:49) — `public async Task<IActionResult> Refresh()` |
| Chữ ký | `public async Task<IActionResult> Refresh()` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc session cookie.
2. RefreshSessionAsync.
3. Nếu null xóa cookie và trả401.
4. Nếu hợp lệ thay cookie rồi trả authStrength/expiresAt.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Thiếu cookie hoặc refresh thất bại trả401 và xóa cookie; expiry do server cấp.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `Cookies.TryGetValue`, `ApiProblem.Result`, `_sessionService.RefreshSessionAsync`, `Cookies.Delete`, `JsonSerializer.Serialize`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-003"></a>
## IDENTITY-003 — Kiểm tra membership tổ chức

### Ví dụ contract tĩnh

Request GET /api/org/{orgId}/resource: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/org/{orgId}/resource |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [OrgController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:32) — `public IActionResult GetResource(string orgId)` |
| Chữ ký | `public IActionResult GetResource(string orgId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: orgId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu kiểm tra membership tổ chức với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua JsonSerializer.Serialize; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `JsonSerializer.Serialize`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-004"></a>
## IDENTITY-004 — Kiểm tra membership và ẩn tenant

### Ví dụ contract tĩnh

Request GET /api/org/{orgId}/resource-hidden: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/org/{orgId}/resource-hidden |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [OrgController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:45) — `public async Task<IActionResult> GetResourceHidden(string orgId)` |
| Chữ ký | `public async Task<IActionResult> GetResourceHidden(string orgId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: orgId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu kiểm tra membership và ẩn tenant với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua ApiProblem.Result, string.IsNullOrEmpty, _orgAuth.IsMemberAsync, JsonSerializer.Serialize; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `ApiProblem.Result`, `string.IsNullOrEmpty`, `_orgAuth.IsMemberAsync`, `JsonSerializer.Serialize`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-005"></a>
## IDENTITY-005 — Khởi tạo đăng nhập OIDC

**Transport thực tế:** thành công trả HTTP 302 tới authorization endpoint và đặt cookie `oidc_login`; không có JSON success body. Lỗi `returnUrl` trả Problem Details 400.

### Ví dụ contract tĩnh

Request GET /auth/login: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /auth/login |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [AuthController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:24) — `public IActionResult Login([FromServices] SessionService sessionService, [FromQuery] string returnUrl = "/")` |
| Chữ ký | `public IActionResult Login([FromServices] SessionService sessionService, [FromQuery] string returnUrl = "/")` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate returnUrl.
2. Tạo state/verifier/challenge.
3. Bảo vệ login-state bằng DataProtection và đặt cookie.
4. Redirect Keycloak với clientId, redirectUri, response_type=code và code_challenge_method=S256.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Mã/nhãn xuất hiện trong nguồn liên quan: `S256`, `PKCE`.
- ResolveReturnUrl chỉ chấp nhận URL tương đối an toàn/allowlist; tạo PKCE verifier/challenge S256 và state; cookie oidc_login HttpOnly, SameSite Lax, TTL10phút; Secure theo HTTPS.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_authOptions.ResolveReturnUrl`, `ApiProblem.Result`, `Pkce.CreateVerifier`, `Pkce.CreateChallenge`, `Guid.NewGuid`, `Cookies.Append`, `OidcLoginStateCodec.Protect`, `TimeSpan.FromMinutes`, `string.IsNullOrWhiteSpace`, `Authority.TrimEnd`, `Uri.EscapeDataString`, `_logger.LogInformation`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-006"></a>
## IDENTITY-006 — Đổi authorization code thành phiên

**Transport thực tế:** thành công đặt cookie phiên, xóa cookie login state và trả HTTP 302 tới return URL đã bảo vệ; lỗi state/code trả 400, lỗi token upstream trả 502.

### Ví dụ contract tĩnh

Request GET /auth/callback: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /auth/callback |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [AuthController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:75) — `public async Task<IActionResult> Callback( [FromQuery] string? code, [FromQuery] string? state, [FromServices] SessionService sessionService)` |
| Chữ ký | `public async Task<IActionResult> Callback( [FromQuery] string? code, [FromQuery] string? state, [FromServices] SessionService sessionService)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra code và unprotect cookie.
2. So state.
3. ExchangeCodeForSessionAsync với verifier.
4. Provision user nội bộ và kiểm tra trạng thái tài khoản.
5. Tạo cookie session và redirect ReturnUrl.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- code/state và cookie oidc_login bắt buộc; state khớp chính xác; lỗi exchange trả502; successful callback đặt ticketing_session rồi xóa login-state.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `string.IsNullOrEmpty`, `ApiProblem.Result`, `Cookies.TryGetValue`, `OidcLoginStateCodec.Unprotect`, `string.Equals`, `sessionService.ExchangeCodeForSessionAsync`, `Cookies.Append`, `Cookies.Delete`, `_logger.LogError`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-007"></a>
## IDENTITY-007 — Đăng xuất và thu hồi phiên

### Ví dụ contract tĩnh

Request POST /auth/logout:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /auth/logout |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [AuthController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:134) — `public async Task<IActionResult> Logout([FromServices] SessionService sessionService)` |
| Chữ ký | `public async Task<IActionResult> Logout([FromServices] SessionService sessionService)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc session cookie.
2. RevokeSessionAsync.
3. Xóa ba cookie auth/CSRF/login-state.
4. Trả success.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Mã/nhãn xuất hiện trong nguồn liên quan: `XSRF`, `TOKEN`.
- POST có CSRF; revoke session nếu tồn tại; xóa ticketing_session,XSRF-TOKEN,oidc_login; gọi lặp không tạo phiên mới.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_logger.LogInformation`, `Cookies.TryGetValue`, `sessionService.RevokeSessionAsync`, `Cookies.Delete`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-008"></a>
## IDENTITY-008 — Tra cứu audit

### Ví dụ contract tĩnh

Request GET /api/v1/identity/audit: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/audit |
| Auth | Authenticated; permission `identity.audit.read.global` |
| Điểm vào | [AuditController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuditController.cs:25) — `public async Task<IActionResult> QueryAuditLogs( [FromQuery] string? action, [FromQuery] Guid? actorUserId, [FromQuery] string? targetType, [FromQuery] string? targetId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)` |
| Chữ ký | `public async Task<IActionResult> QueryAuditLogs( [FromQuery] string? action, [FromQuery] Guid? actorUserId, [FromQuery] string? targetType, [FromQuery] string? targetId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Áp policy global audit.
2. Map filters.
3. QueryAsync có paging.
4. Trả PagedResult audit, không lộ secrets.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- action,actorUserId,targetType,targetId optional; page1/pageSize20; cần quyền identity.audit.read.global.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_auditLogService.QueryAsync`, `JsonSerializer.Serialize`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-009"></a>
## IDENTITY-009 — Liệt kê người dùng

### Ví dụ contract tĩnh

Request GET /api/v1/identity/users: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/users |
| Auth | Authenticated; permission `identity.users.read.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:34) — `public async Task<IActionResult> List()` |
| Chữ ký | `public async Task<IActionResult> List()` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu liệt kê người dùng với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _users.ListAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.ListAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-010"></a>
## IDENTITY-010 — Xem chi tiết người dùng

### Ví dụ contract tĩnh

Request GET /api/v1/identity/users/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/users/{id:guid} |
| Auth | Authenticated; permission `identity.users.read.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:42) — `public async Task<IActionResult> Get(Guid id)` |
| Chữ ký | `public async Task<IActionResult> Get(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem chi tiết người dùng với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _users.GetAsync, ApiProblem.Result; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.GetAsync`, `ApiProblem.Result`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-011"></a>
## IDENTITY-011 — Cập nhật người dùng

### Ví dụ contract tĩnh

Request PATCH /api/v1/identity/users/{id:guid}:

~~~json
{
  "displayName": "Mẫu minh họa",
  "email": "buyer@example.invalid",
  "expectedRowVersion": 1
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | PATCH /api/v1/identity/users/{id:guid} |
| Auth | Authenticated; permission `identity.users.update.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:52) — `public async Task<IActionResult> Update(Guid id, [FromBody] UserUpdateRequest request)` |
| Chữ ký | `public async Task<IActionResult> Update(Guid id, [FromBody] UserUpdateRequest request)` |
| Schema liên quan | [UserUpdateRequest](#schema-userupdaterequest) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UserUpdateRequest](#schema-userupdaterequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh identity.users.update.global.
2. Gửi ID và UserUpdateRequest tới UpdateAsync.
3. Conditional UPDATE theo id/row_version; ghi audit trong transaction.
4. Đọc user mới và trả; stale trả409, không tìm thấy404.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- ExpectedRowVersion bắt buộc bằng version hiện tại; UPDATE conditional; nếu user tồn tại nhưng stale409. DisplayName/Email theo request, actor không từ body.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.UpdateAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-012"></a>
## IDENTITY-012 — Khóa tài khoản tạm thời

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/lock:

~~~json
{
  "durationMinutes": 1,
  "reason": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/lock |
| Auth | Authenticated; permission `identity.users.lock.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:60) — `public async Task<IActionResult> Lock(Guid id, [FromBody] UserLockRequest request)` |
| Chữ ký | `public async Task<IActionResult> Lock(Guid id, [FromBody] UserLockRequest request)` |
| Schema liên quan | [UserLockRequest](#schema-userlockrequest) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UserLockRequest](#schema-userlockrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Lock.
3. Gọi IUserAdminService.LockAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `ApiProblem.Result`, `_users.LockAsync`, `TimeSpan.FromMinutes`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-013"></a>
## IDENTITY-013 — Mở khóa tạm thời

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/unlock:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/unlock |
| Auth | Authenticated; permission `identity.users.lock.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:73) — `public async Task<IActionResult> Unlock(Guid id)` |
| Chữ ký | `public async Task<IActionResult> Unlock(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Unlock.
3. Gọi IUserAdminService.UnlockAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.UnlockAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-014"></a>
## IDENTITY-014 — Cấm tài khoản

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/ban:

~~~json
{
  "reason": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/ban |
| Auth | Authenticated; permission `identity.users.ban.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:81) — `public async Task<IActionResult> Ban(Guid id, [FromBody] UserReasonRequest? request)` |
| Chữ ký | `public async Task<IActionResult> Ban(Guid id, [FromBody] UserReasonRequest? request)` |
| Schema liên quan | [UserReasonRequest](#schema-userreasonrequest) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UserReasonRequest](#schema-userreasonrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Ban.
3. Gọi IUserAdminService.BanAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.BanAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-015"></a>
## IDENTITY-015 — Bỏ cấm tài khoản

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/unban:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/unban |
| Auth | Authenticated; permission `identity.users.ban.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:89) — `public async Task<IActionResult> Unban(Guid id)` |
| Chữ ký | `public async Task<IActionResult> Unban(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Unban.
3. Gọi IUserAdminService.UnbanAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.UnbanAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-016"></a>
## IDENTITY-016 — Vô hiệu hóa tài khoản

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/disable:

~~~json
{
  "reason": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/disable |
| Auth | Authenticated; permission `identity.users.ban.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:97) — `public async Task<IActionResult> Disable(Guid id, [FromBody] UserReasonRequest? request)` |
| Chữ ký | `public async Task<IActionResult> Disable(Guid id, [FromBody] UserReasonRequest? request)` |
| Schema liên quan | [UserReasonRequest](#schema-userreasonrequest) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UserReasonRequest](#schema-userreasonrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Disable.
3. Gọi IUserAdminService.DisableAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.DisableAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-017"></a>
## IDENTITY-017 — Kích hoạt tài khoản

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/enable:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/enable |
| Auth | Authenticated; permission `identity.users.ban.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:105) — `public async Task<IActionResult> Enable(Guid id)` |
| Chữ ký | `public async Task<IActionResult> Enable(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Enable.
3. Gọi IUserAdminService.EnableAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.EnableAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-018"></a>
## IDENTITY-018 — Thu hồi mọi phiên người dùng

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{id:guid}/revoke-sessions:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{id:guid}/revoke-sessions |
| Auth | Authenticated; permission `identity.users.update.global` |
| Điểm vào | [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:113) — `public async Task<IActionResult> RevokeSessions(Guid id)` |
| Chữ ký | `public async Task<IActionResult> RevokeSessions(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi RevokeSessions.
3. Gọi IUserAdminService.RevokeSessionsAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_users.RevokeSessionsAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-019"></a>
## IDENTITY-019 — Liệt kê vai trò

### Ví dụ contract tĩnh

Request GET /api/v1/identity/roles: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/roles |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:45) — `public async Task<IActionResult> ListRoles([FromQuery] string? scope)` |
| Chữ ký | `public async Task<IActionResult> ListRoles([FromQuery] string? scope)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.ListAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.ListAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-020"></a>
## IDENTITY-020 — Tạo vai trò

### Ví dụ contract tĩnh

Request POST /api/v1/identity/roles:

~~~json
{
  "name": "Sự kiện minh họa",
  "description": "Mẫu minh họa",
  "scope": "Mẫu minh họa",
  "isSystem": false
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/roles |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:53) — `public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request)` |
| Chữ ký | `public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request)` |
| Schema liên quan | [CreateRoleRequest](#schema-createrolerequest) |

### Request

Body/query model: [CreateRoleRequest](#schema-createrolerequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.CreateAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.CreateAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-021"></a>
## IDENTITY-021 — Sửa vai trò

### Ví dụ contract tĩnh

Request PUT /api/v1/identity/roles/{id:guid}:

~~~json
{
  "name": "Sự kiện minh họa",
  "description": "Mẫu minh họa",
  "expectedRowVersion": 1
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | PUT /api/v1/identity/roles/{id:guid} |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:61) — `public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request)` |
| Chữ ký | `public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request)` |
| Schema liên quan | [UpdateRoleRequest](#schema-updaterolerequest) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UpdateRoleRequest](#schema-updaterolerequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.UpdateAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.UpdateAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-022"></a>
## IDENTITY-022 — Xóa vai trò

### Ví dụ contract tĩnh

Request DELETE /api/v1/identity/roles/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/v1/identity/roles/{id:guid} |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:69) — `public async Task<IActionResult> DeleteRole(Guid id)` |
| Chữ ký | `public async Task<IActionResult> DeleteRole(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.DeleteAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.DeleteAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-023"></a>
## IDENTITY-023 — Liệt kê quyền

### Ví dụ contract tĩnh

Request GET /api/v1/identity/permissions: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/permissions |
| Auth | Authenticated; permission `identity.permissions.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:77) — `public async Task<IActionResult> ListPermissions()` |
| Chữ ký | `public async Task<IActionResult> ListPermissions()` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _permissions.ListAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_permissions.ListAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-024"></a>
## IDENTITY-024 — Tạo quyền

### Ví dụ contract tĩnh

Request POST /api/v1/identity/permissions:

~~~json
{
  "key": "Mẫu minh họa",
  "module": "Mẫu minh họa",
  "scope": "Mẫu minh họa",
  "description": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/permissions |
| Auth | Authenticated; permission `identity.permissions.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:85) — `public async Task<IActionResult> CreatePermission([FromBody] CreatePermissionRequest request)` |
| Chữ ký | `public async Task<IActionResult> CreatePermission([FromBody] CreatePermissionRequest request)` |
| Schema liên quan | [CreatePermissionRequest](#schema-createpermissionrequest) |

### Request

Body/query model: [CreatePermissionRequest](#schema-createpermissionrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _permissions.CreateAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_permissions.CreateAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-025"></a>
## IDENTITY-025 — Xem quyền của vai trò

### Ví dụ contract tĩnh

Request GET /api/v1/identity/roles/{roleId:guid}/permissions: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/roles/{roleId:guid}/permissions |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:93) — `public async Task<IActionResult> GetRolePermissions(Guid roleId)` |
| Chữ ký | `public async Task<IActionResult> GetRolePermissions(Guid roleId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: roleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.GetPermissionSnapshotAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.GetPermissionSnapshotAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-026"></a>
## IDENTITY-026 — Gán quyền cho vai trò

### Ví dụ contract tĩnh

Request POST /api/v1/identity/roles/{roleId:guid}/permissions:

~~~json
{
  "permissionId": "11111111-1111-4111-8111-111111111111",
  "orgId": "11111111-1111-4111-8111-111111111111",
  "effect": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/roles/{roleId:guid}/permissions |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:101) — `public async Task<IActionResult> AddRolePermission(Guid roleId, [FromBody] AssignPermissionRequest request)` |
| Chữ ký | `public async Task<IActionResult> AddRolePermission(Guid roleId, [FromBody] AssignPermissionRequest request)` |
| Schema liên quan | [AssignPermissionRequest](#schema-assignpermissionrequest) |

### Request

Route: roleId: uuid/string theo route constraint Body/query model: [AssignPermissionRequest](#schema-assignpermissionrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.AddPermissionAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.AddPermissionAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-027"></a>
## IDENTITY-027 — Bỏ quyền khỏi vai trò

### Ví dụ contract tĩnh

Request DELETE /api/v1/identity/roles/{roleId:guid}/permissions/{permissionId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/v1/identity/roles/{roleId:guid}/permissions/{permissionId:guid} |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:109) — `public async Task<IActionResult> RemoveRolePermission(Guid roleId, Guid permissionId)` |
| Chữ ký | `public async Task<IActionResult> RemoveRolePermission(Guid roleId, Guid permissionId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: roleId: uuid/string theo route constraint; permissionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.RemovePermissionAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_roles.RemovePermissionAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-028"></a>
## IDENTITY-028 — Xem vai trò của user

### Ví dụ contract tĩnh

Request GET /api/v1/identity/users/{userId:guid}/roles: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/users/{userId:guid}/roles |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:117) — `public async Task<IActionResult> GetUserRoles(Guid userId)` |
| Chữ ký | `public async Task<IActionResult> GetUserRoles(Guid userId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.ListForUserAsync, assignments.Where.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userRoles.ListForUserAsync`, `assignments.Where`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-029"></a>
## IDENTITY-029 — Gán vai trò cho user

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{userId:guid}/roles:

~~~json
{
  "roleId": "11111111-1111-4111-8111-111111111111",
  "orgId": "11111111-1111-4111-8111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{userId:guid}/roles |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:126) — `public async Task<IActionResult> AssignUserRole(Guid userId, [FromBody] AssignRoleRequest request)` |
| Chữ ký | `public async Task<IActionResult> AssignUserRole(Guid userId, [FromBody] AssignRoleRequest request)` |
| Schema liên quan | [AssignRoleRequest](#schema-assignrolerequest) |

### Request

Route: userId: uuid/string theo route constraint Body/query model: [AssignRoleRequest](#schema-assignrolerequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userRoles.AssignAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-030"></a>
## IDENTITY-030 — Bỏ vai trò khỏi user

### Ví dụ contract tĩnh

Request DELETE /api/v1/identity/users/{userId:guid}/roles/{roleId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/v1/identity/users/{userId:guid}/roles/{roleId:guid} |
| Auth | Authenticated; permission `identity.roles.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:134) — `public async Task<IActionResult> RemoveUserRole(Guid userId, Guid roleId)` |
| Chữ ký | `public async Task<IActionResult> RemoveUserRole(Guid userId, Guid roleId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: userId: uuid/string theo route constraint; roleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userRoles.RemoveAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-031"></a>
## IDENTITY-031 — Xem override quyền user

### Ví dụ contract tĩnh

Request GET /api/v1/identity/users/{userId:guid}/permissions: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/identity/users/{userId:guid}/permissions |
| Auth | Authenticated; permission `identity.permissions.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:142) — `public async Task<IActionResult> GetUserPermissions(Guid userId)` |
| Chữ ký | `public async Task<IActionResult> GetUserPermissions(Guid userId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.ListAtScopeAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userPermissions.ListAtScopeAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-032"></a>
## IDENTITY-032 — Gán override quyền user

### Ví dụ contract tĩnh

Request POST /api/v1/identity/users/{userId:guid}/permissions:

~~~json
{
  "permissionId": "11111111-1111-4111-8111-111111111111",
  "orgId": "11111111-1111-4111-8111-111111111111",
  "effect": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/identity/users/{userId:guid}/permissions |
| Auth | Authenticated; permission `identity.permissions.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:150) — `public async Task<IActionResult> AssignUserPermission(Guid userId, [FromBody] AssignPermissionRequest request)` |
| Chữ ký | `public async Task<IActionResult> AssignUserPermission(Guid userId, [FromBody] AssignPermissionRequest request)` |
| Schema liên quan | [AssignPermissionRequest](#schema-assignpermissionrequest) |

### Request

Route: userId: uuid/string theo route constraint Body/query model: [AssignPermissionRequest](#schema-assignpermissionrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userPermissions.AssignAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-033"></a>
## IDENTITY-033 — Bỏ override quyền user

### Ví dụ contract tĩnh

Request DELETE /api/v1/identity/users/{userId:guid}/permissions/{permissionId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/v1/identity/users/{userId:guid}/permissions/{permissionId:guid} |
| Auth | Authenticated; permission `identity.permissions.manage.global` |
| Điểm vào | [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:158) — `public async Task<IActionResult> RemoveUserPermission(Guid userId, Guid permissionId)` |
| Chữ ký | `public async Task<IActionResult> RemoveUserPermission(Guid userId, Guid permissionId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: userId: uuid/string theo route constraint; permissionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userPermissions.RemoveAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-034"></a>
## IDENTITY-034 — Xem vai trò thành viên tổ chức

### Ví dụ contract tĩnh

Request GET /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles |
| Auth | Authenticated; permission `identity.roles.manage.org` |
| Điểm vào | [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:39) — `public async Task<IActionResult> GetMemberRoles(Guid orgId, Guid userId)` |
| Chữ ký | `public async Task<IActionResult> GetMemberRoles(Guid orgId, Guid userId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.ListForUserAsync, assignments.Where.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userRoles.ListForUserAsync`, `assignments.Where`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-035"></a>
## IDENTITY-035 — Gán vai trò trong tổ chức

### Ví dụ contract tĩnh

Request POST /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles:

~~~json
{
  "roleId": "11111111-1111-4111-8111-111111111111",
  "orgId": "11111111-1111-4111-8111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles |
| Auth | Authenticated; permission `identity.roles.manage.org` |
| Điểm vào | [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:48) — `public async Task<IActionResult> AssignMemberRole(Guid orgId, Guid userId, [FromBody] AssignRoleRequest request)` |
| Chữ ký | `public async Task<IActionResult> AssignMemberRole(Guid orgId, Guid userId, [FromBody] AssignRoleRequest request)` |
| Schema liên quan | [AssignRoleRequest](#schema-assignrolerequest) |

### Request

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Body/query model: [AssignRoleRequest](#schema-assignrolerequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userRoles.AssignAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-036"></a>
## IDENTITY-036 — Bỏ vai trò trong tổ chức

### Ví dụ contract tĩnh

Request DELETE /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles/{roleId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles/{roleId:guid} |
| Auth | Authenticated; permission `identity.roles.manage.org` |
| Điểm vào | [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:56) — `public async Task<IActionResult> RemoveMemberRole(Guid orgId, Guid userId, Guid roleId)` |
| Chữ ký | `public async Task<IActionResult> RemoveMemberRole(Guid orgId, Guid userId, Guid roleId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint; roleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userRoles.RemoveAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-037"></a>
## IDENTITY-037 — Xem override thành viên

### Ví dụ contract tĩnh

Request GET /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions |
| Auth | Authenticated; permission `identity.roles.manage.org` |
| Điểm vào | [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:64) — `public async Task<IActionResult> GetMemberPermissions(Guid orgId, Guid userId)` |
| Chữ ký | `public async Task<IActionResult> GetMemberPermissions(Guid orgId, Guid userId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.ListAtScopeAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userPermissions.ListAtScopeAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-038"></a>
## IDENTITY-038 — Gán override thành viên

### Ví dụ contract tĩnh

Request POST /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions:

~~~json
{
  "permissionId": "11111111-1111-4111-8111-111111111111",
  "orgId": "11111111-1111-4111-8111-111111111111",
  "effect": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions |
| Auth | Authenticated; permission `identity.roles.manage.org` |
| Điểm vào | [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:72) — `public async Task<IActionResult> AssignMemberPermission(Guid orgId, Guid userId, [FromBody] AssignPermissionRequest request)` |
| Chữ ký | `public async Task<IActionResult> AssignMemberPermission(Guid orgId, Guid userId, [FromBody] AssignPermissionRequest request)` |
| Schema liên quan | [AssignPermissionRequest](#schema-assignpermissionrequest) |

### Request

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Body/query model: [AssignPermissionRequest](#schema-assignpermissionrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userPermissions.AssignAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-039"></a>
## IDENTITY-039 — Bỏ override thành viên

### Ví dụ contract tĩnh

Request DELETE /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions/{permissionId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions/{permissionId:guid} |
| Auth | Authenticated; permission `identity.roles.manage.org` |
| Điểm vào | [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:80) — `public async Task<IActionResult> RemoveMemberPermission(Guid orgId, Guid userId, Guid permissionId)` |
| Chữ ký | `public async Task<IActionResult> RemoveMemberPermission(Guid orgId, Guid userId, Guid permissionId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint; permissionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_userPermissions.RemoveAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="IDENTITY-040"></a>
## IDENTITY-040 — Onboarding và trạng thái tổ chức

### Ví dụ contract tĩnh

Request POST /api/v1/orgs; POST /api/v1/orgs/{id}/review:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | POST /api/v1/orgs; POST /api/v1/orgs/{id}/review |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [IdentityModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs:1) — `Task<OrganizationView> ReviewOrganizationAsync(Guid orgId, string decision, string reason, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<OrganizationView> ReviewOrganizationAsync(Guid orgId, string decision, string reason, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

legalName,contactEmail,payoutReference; review decision Activate|Suspend|Reject và reason.

### Response

OrganizationView {id,legalName,status,reviewedAt};400/403/404/409.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Organizer gửi pháp nhân/liên hệ/payout.
2. Admin kiểm tra hồ sơ theo policy.
3. Draft sang PendingReview rồi Active/Suspended.
4. Audit reason và áp scope cho event.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Identity có role/member management nhưng chưa có onboarding tổ chức và workflow duyệt pháp nhân của MVP.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Đề xuất bổ sung trong Identity tổ chức, không sao chép bank fields mỗi event thành onboarding; trả DTO masking; chỉ Active mới mở bán.

<a id="IDENTITY-041"></a>
## IDENTITY-041 — Kiểm tra quyền effective và cache invalidation

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [AuthorizationDecisionService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/AuthorizationDecisionService.cs:68) — `public async Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)` |
| Chữ ký | `public async Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc global effects.
2. Nếu org scope xác minh active member.
3. Hợp nhất role/override trong scope cho phép.
4. Có deny thì từ chối; thiếu allow mặc định từ chối.
5. Cache kiểm tra role version và invalidation khi thay đổi.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Code có deny-wins/default-deny; user override invalidation memory cần kiểm chứng freshness trên replica khác.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Identity/Infrastructure/AuthorizationDecisionService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Acceptance revoke override/membership ở A phải bị từ chối ở B trong giới hạn được định nghĩa; dùng database revision khi cần, không thêm distributed cache nếu revision check đủ.

<a id="IDENTITY-042"></a>
## IDENTITY-042 — MFA bắt buộc cho vai trò đặc quyền

### Ví dụ contract tĩnh

Request Authorization policy trên admin/review/refund:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | Authorization policy trên admin/review/refund |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [IdentityModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs:1) — `Task<bool> RequireStrongAuthenticationAsync(ClaimsPrincipal principal, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<bool> RequireStrongAuthenticationAsync(ClaimsPrincipal principal, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đăng nhập bằng OIDC.
2. Đọc evidence MFA từ token đã validate.
3. Với admin/organizer owner cần step-up nếu thiếu.
4. Chỉ cho thao tác đặc quyền sau MFA.
5. Audit auth strength.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- MVP yêu cầu MFA; chưa thấy policy API kiểm tra acr/amr cho toàn bộ vai trò đặc quyền.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm policy mapping verified acr/amr và Keycloak realm policy; không tin claim do client gửi; chứng minh tài khoản admin không MFA bị từ chối.

## Phụ lục schema DTO/model

<a id="schema-assignpermissionrequest"></a>
### AssignPermissionRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:40](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:40). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `permissionId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `orgId` | `Guid?` | nullable; default `null` | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `effect` | `string` | không có required explicit; default `"allow"` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-assignrolerequest"></a>
### AssignRoleRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:38](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:38). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `roleId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `orgId` | `Guid?` | nullable; default `null` | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |

<a id="schema-createpermissionrequest"></a>
### CreatePermissionRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:27](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:27). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `key` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `module` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `scope` | `string` | không có required explicit; default `"both"` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `description` | `string?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-createrolerequest"></a>
### CreateRoleRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:23](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:23). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `name` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `scope` | `string` | không có required explicit; default `"global"` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isSystem` | `bool` | không có required explicit; default `false` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-updaterolerequest"></a>
### UpdateRoleRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:25](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:25). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `name` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `expectedRowVersion` | `int` | required | Gửi lại version đã đọc; stale trả409, không ghi đè. |

<a id="schema-userlockrequest"></a>
### UserLockRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:36](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:36). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `durationMinutes` | `int` | không có required explicit; default `15` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `reason` | `string?` | nullable; default `null` | Ghi lý do nghiệp vụ; đề xuất1..1000ký tự cho thao tác bắt buộc lý do. |

<a id="schema-userreasonrequest"></a>
### UserReasonRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:42](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:42). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `reason` | `string?` | nullable; default `null` | Ghi lý do nghiệp vụ; đề xuất1..1000ký tự cho thao tác bắt buộc lý do. |

<a id="schema-userupdaterequest"></a>
### UserUpdateRequest

Nguồn: [production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:34](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/RbacDtos.cs:34). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `displayName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `email` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `expectedRowVersion` | `int` | required | Gửi lại version đã đọc; stale trả409, không ghi đè. |
