# Notification — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận. Dependency chung: Brevo, Firebase FCM, Telegram simulation, RabbitMQ, SignalR, PostgreSQL, Identity.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Notification"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [TemplatesController.cs](../../production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [SignalRInternalController.cs](../../production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [PreferencesController.cs](../../production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [NotificationsController.cs](../../production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [NotificationQueryController.cs](../../production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [DeviceTokensController.cs](../../production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [EmailService.cs](../../production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [SmsService.cs](../../production/backend/src/Modules/Ticketing.Notification/Infrastructure/Sms/SmsService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [FcmService.cs](../../production/backend/src/Modules/Ticketing.Notification/Infrastructure/PushNotification/FcmService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [ScheduledNotificationWorker.cs](../../production/backend/src/Modules/Ticketing.Notification/Workers/ScheduledNotificationWorker.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [GenericNotificationWorker.cs](../../production/backend/src/Modules/Ticketing.Notification/Workers/GenericNotificationWorker.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [NotificationAttachments](../00-tong-quan/schema-du-lieu-production.md#table-notificationattachments) | NotificationAttachment | Id | NotificationId; NotificationId → NotificationEntity ON DELETE CASCADE |
| [Notifications](../00-tong-quan/schema-du-lieu-production.md#table-notifications) | NotificationEntity | Id | CreatedAt; ExpiredAt; Status; TemplateId; UserId; UserId, IsRead; TemplateId → NotificationTemplate ON DELETE RESTRICT |
| [NotificationLogs](../00-tong-quan/schema-du-lieu-production.md#table-notificationlogs) | NotificationLog | Id | CreatedAt; NotificationId; Status; NotificationId, Channel UNIQUE PARTIAL; NotificationId → NotificationEntity ON DELETE CASCADE |
| [NotificationTemplates](../00-tong-quan/schema-du-lieu-production.md#table-notificationtemplates) | NotificationTemplate | Id | Code UNIQUE; IsActive |
| [NotificationTemplateVersions](../00-tong-quan/schema-du-lieu-production.md#table-notificationtemplateversions) | NotificationTemplateVersion | Id | TemplateId, Version UNIQUE; TemplateId → NotificationTemplate ON DELETE CASCADE |
| [NotificationUsers](../00-tong-quan/schema-du-lieu-production.md#table-notificationusers) | NotificationUser | Id | Email; PhoneNumber |
| [ScheduledNotifications](../00-tong-quan/schema-du-lieu-production.md#table-schedulednotifications) | ScheduledNotification | Id | Status; UserId; ScheduledAt, Status |
| [UserDeviceTokens](../00-tong-quan/schema-du-lieu-production.md#table-userdevicetokens) | UserDeviceToken | Id | LastUsedAt; Token UNIQUE; UserId; UserId, IsActive |
| [UserNotificationPreferences](../00-tong-quan/schema-du-lieu-production.md#table-usernotificationpreferences) | UserNotificationPreference | Id | UserId, NotificationType UNIQUE |

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: Brevo, Firebase FCM, Telegram simulation, RabbitMQ, SignalR, PostgreSQL, Identity.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Brevo__ApiKey, Firebase__*, RabbitMQ__*, Telegram__*.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="NOTIFICATION-001"></a>
## NOTIFICATION-001 — Liệt kê template

### Ví dụ contract tĩnh

Request GET /api/notification-templates: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "code": "Mẫu minh họa",
    "name": "Sự kiện minh họa",
    "currentVersion": 1,
    "isActive": false,
    "isPushEnabled": false,
    "isEmailEnabled": "buyer@example.invalid",
    "isSmsEnabled": false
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
| HTTP/event/job | GET /api/notification-templates |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:30) — `public async Task<ActionResult<ApiResponse<List<TemplateDto>>>> GetAll(CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<TemplateDto>>>> GetAll(CancellationToken ct)` |
| Schema liên quan | [TemplateDto](#schema-templatedto), [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [TemplateDto](#schema-templatedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu liệt kê template với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetAll; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-002"></a>
## NOTIFICATION-002 — Xem template theo ID

### Ví dụ contract tĩnh

Request GET /api/notification-templates/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "code": "Mẫu minh họa",
    "name": "Sự kiện minh họa",
    "currentVersion": 1,
    "isActive": false,
    "isPushEnabled": false,
    "isEmailEnabled": "buyer@example.invalid",
    "isSmsEnabled": false,
    "versions": []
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
| HTTP/event/job | GET /api/notification-templates/{id:guid} |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:55) — `public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetById(Guid id, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetById(Guid id, CancellationToken ct)` |
| Schema liên quan | [TemplateDetailDto](#schema-templatedetaildto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [TemplateDetailDto](#schema-templatedetaildto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem template theo id với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetById; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-003"></a>
## NOTIFICATION-003 — Xem template theo mã

### Ví dụ contract tĩnh

Request GET /api/notification-templates/by-code/{code}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "code": "Mẫu minh họa",
    "name": "Sự kiện minh họa",
    "currentVersion": 1,
    "isActive": false,
    "isPushEnabled": false,
    "isEmailEnabled": "buyer@example.invalid",
    "isSmsEnabled": false,
    "versions": []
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
| HTTP/event/job | GET /api/notification-templates/by-code/{code} |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:74) — `public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetByCode(string code, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetByCode(string code, CancellationToken ct)` |
| Schema liên quan | [TemplateDetailDto](#schema-templatedetaildto), [ApiResponse](#schema-apiresponse) |

### Request

Route: code: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [TemplateDetailDto](#schema-templatedetaildto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem template theo mã với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetByCode; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-004"></a>
## NOTIFICATION-004 — Tạo template

### Ví dụ contract tĩnh

Request POST /api/notification-templates:

~~~json
{
  "code": "Mẫu minh họa",
  "name": "Sự kiện minh họa",
  "isPushEnabled": false,
  "isEmailEnabled": "buyer@example.invalid",
  "isSmsEnabled": false
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "code": "Mẫu minh họa",
    "name": "Sự kiện minh họa",
    "currentVersion": 1,
    "isActive": false,
    "isPushEnabled": false,
    "isEmailEnabled": "buyer@example.invalid",
    "isSmsEnabled": false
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
| HTTP/event/job | POST /api/notification-templates |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:93) — `public async Task<ActionResult<ApiResponse<TemplateDto>>> Create( [FromBody] CreateTemplateRequest request, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TemplateDto>>> Create( [FromBody] CreateTemplateRequest request, CancellationToken ct)` |
| Schema liên quan | [TemplateDto](#schema-templatedto), [CreateTemplateRequest](#schema-createtemplaterequest), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [CreateTemplateRequest](#schema-createtemplaterequest)

### Response

Thành công trả envelope chứa [TemplateDto](#schema-templatedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor gửi yêu cầu tạo template cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện NotificationTemplates.AnyAsync, NotificationTemplate.Create, template.UpdateChannelConfig, NotificationTemplates.Add, _context.SaveChangesAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 409 khi trạng thái hoặc phiên bản xung đột.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `NotificationTemplates.AnyAsync`, `NotificationTemplate.Create`, `template.UpdateChannelConfig`, `NotificationTemplates.Add`, `_context.SaveChangesAsync`, `_logger.LogInformation`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-005"></a>
## NOTIFICATION-005 — Cập nhật template

### Ví dụ contract tĩnh

Request PUT /api/notification-templates/{id:guid}:

~~~json
{
  "isPushEnabled": false,
  "isEmailEnabled": "buyer@example.invalid",
  "isSmsEnabled": false
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | PUT /api/notification-templates/{id:guid} |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:129) — `public async Task<ActionResult<ApiResponse<bool>>> Update( Guid id, [FromBody] UpdateTemplateRequest request, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> Update( Guid id, [FromBody] UpdateTemplateRequest request, CancellationToken ct)` |
| Schema liên quan | [UpdateTemplateRequest](#schema-updatetemplaterequest), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UpdateTemplateRequest](#schema-updatetemplaterequest)

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor gửi yêu cầu cập nhật template cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện NotificationTemplates.FindAsync, template.UpdateChannelConfig, _context.SaveChangesAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `NotificationTemplates.FindAsync`, `template.UpdateChannelConfig`, `_context.SaveChangesAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-006"></a>
## NOTIFICATION-006 — Liệt kê phiên bản template

### Ví dụ contract tĩnh

Request GET /api/notification-templates/{id:guid}/versions: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "templateId": "11111111-1111-4111-8111-111111111111",
    "version": 1,
    "pushTitle": null,
    "pushContent": null,
    "pushImageUrl": null,
    "emailSubject": null,
    "emailHtmlContent": null,
    "emailInlineImageUrl": null,
    "smsTextContent": null,
    "variables": null,
    "language": null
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
| HTTP/event/job | GET /api/notification-templates/{id:guid}/versions |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:148) — `public async Task<ActionResult<ApiResponse<List<TemplateVersionDto>>>> GetVersions(Guid id, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<TemplateVersionDto>>>> GetVersions(Guid id, CancellationToken ct)` |
| Schema liên quan | [TemplateVersionDto](#schema-templateversiondto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [TemplateVersionDto](#schema-templateversiondto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu liệt kê phiên bản template với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetVersions; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-007"></a>
## NOTIFICATION-007 — Xem phiên bản template

### Ví dụ contract tĩnh

Request GET /api/notification-templates/{id:guid}/versions/{versionId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "templateId": "11111111-1111-4111-8111-111111111111",
    "version": 1,
    "pushTitle": null,
    "pushContent": null,
    "pushImageUrl": null,
    "emailSubject": null,
    "emailHtmlContent": null,
    "emailInlineImageUrl": null,
    "smsTextContent": null,
    "variables": null,
    "language": null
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
| HTTP/event/job | GET /api/notification-templates/{id:guid}/versions/{versionId:guid} |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:164) — `public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> GetVersion( Guid id, Guid versionId, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> GetVersion( Guid id, Guid versionId, CancellationToken ct)` |
| Schema liên quan | [TemplateVersionDto](#schema-templateversiondto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint; versionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [TemplateVersionDto](#schema-templateversiondto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem phiên bản template với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetVersion; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.

<a id="NOTIFICATION-008"></a>
## NOTIFICATION-008 — Thêm phiên bản template

### Ví dụ contract tĩnh

Request POST /api/notification-templates/{id:guid}/versions:

~~~json
{
  "pushTitle": null,
  "pushContent": null,
  "pushImageUrl": null,
  "emailSubject": null,
  "emailHtmlContent": null,
  "emailInlineImageUrl": null,
  "smsTextContent": null,
  "variables": null,
  "language": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "templateId": "11111111-1111-4111-8111-111111111111",
    "version": 1,
    "pushTitle": null,
    "pushContent": null,
    "pushImageUrl": null,
    "emailSubject": null,
    "emailHtmlContent": null,
    "emailInlineImageUrl": null,
    "smsTextContent": null,
    "variables": null,
    "language": null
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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/notification-templates/{id:guid}/versions |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:183) — `public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> AddVersion( Guid id, [FromBody] CreateTemplateVersionRequest request, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> AddVersion( Guid id, [FromBody] CreateTemplateVersionRequest request, CancellationToken ct)` |
| Schema liên quan | [TemplateVersionDto](#schema-templateversiondto), [CreateTemplateVersionRequest](#schema-createtemplateversionrequest), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [CreateTemplateVersionRequest](#schema-createtemplateversionrequest)

### Response

Thành công trả envelope chứa [TemplateVersionDto](#schema-templateversiondto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra template tồn tại.
2. Đọc Max(version).
3. Tạo snapshot nội dung version mới.
4. Save version.
5. Update parent.CurrentVersion.
6. Trả201 version.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Version tăng1 theo parent; language defaultvi; Variables danh sách placeholder; cần unique(templateId,version) và transaction parent.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template. Max(version)+1 và cập nhật CurrentVersion ở hai lần ghi, có race và trạng thái nửa chừng.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `NotificationTemplateVersion.Create`, `NotificationTemplateVersions.Add`, `_context.SaveChangesAsync`, `s.SetProperty`, `_logger.LogInformation`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi. Khóa parent template trong transaction, tạo version unique(templateId,version), cập nhật current và commit cùng lúc; retry conflict hữu hạn.

<a id="NOTIFICATION-009"></a>
## NOTIFICATION-009 — Gửi thông báo SignalR nội bộ

### Ví dụ contract tĩnh

Request POST /api/internal/signalr/send:

~~~json
{
  "userId": "11111111-1111-4111-8111-111111111111",
  "payload": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| RATE_LIMITED | 429 | Vượt giới hạn | Actor/IP vượt quota đã cấu hình |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/internal/signalr/send |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [SignalRInternalController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs:30) — `public async Task<ActionResult<ApiResponse<bool>>> SendNotification([FromBody] InternalNotificationRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> SendNotification([FromBody] InternalNotificationRequest request)` |
| Schema liên quan | [InternalNotificationRequest](#schema-internalnotificationrequest), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [InternalNotificationRequest](#schema-internalnotificationrequest)

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh service caller.
2. Validate target/payload.
3. SendNotificationToUserAsync.
4. Trả delivery accepted, không hứa client đã nhận.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Đích service identity riêng; request.UserId là target; payload phải có schema và giới hạn kích thước, không chấp nhận mọi authenticated user.
- [Authorize] cho phép user đã đăng nhập gửi payload tới UserId tùy ý trên /api/internal/signalr/send.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_logger.LogInformation`, `_signalRService.SendNotificationToUserAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chỉ service principal có permission notification.internal.send; chặn route ở ingress public, validate target/payload và rate limit; user thường nhận 403.

<a id="NOTIFICATION-010"></a>
## NOTIFICATION-010 — Đọc lựa chọn nhận thông báo

### Ví dụ contract tĩnh

Request GET /api/preferences: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "notificationType": null,
    "enableApp": false,
    "enableWeb": false,
    "enableEmail": "buyer@example.invalid"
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
| HTTP/event/job | GET /api/preferences |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [PreferencesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:35) — `public async Task<ActionResult<ApiResponse<List<NotificationPreferenceResponse>>>> GetPreferences()` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<NotificationPreferenceResponse>>>> GetPreferences()` |
| Schema liên quan | [NotificationPreferenceResponse](#schema-notificationpreferenceresponse), [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [NotificationPreferenceResponse](#schema-notificationpreferenceresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. Đọc/tạo preference cho mỗi type.
3. Map EnableApp/Web/Email.
4. Trả danh sách.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Lấy enum các NotificationType cho user; chưa có preference thì service tạo mặc định tất cả enabled.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_preferenceService.GetPreferenceAsync`, `preferences.Add`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-011"></a>
## NOTIFICATION-011 — Lưu lựa chọn nhận thông báo

### Ví dụ contract tĩnh

Request PUT /api/preferences:

~~~json
{
  "notificationType": null,
  "enableApp": null,
  "enableWeb": null,
  "enableEmail": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | PUT /api/preferences |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [PreferencesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:64) — `public async Task<ActionResult<ApiResponse<bool>>> UpdatePreference([FromBody] UpdatePreferenceRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> UpdatePreference([FromBody] UpdatePreferenceRequest request)` |
| Schema liên quan | [UpdatePreferenceRequest](#schema-updatepreferencerequest), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [UpdatePreferenceRequest](#schema-updatepreferencerequest)

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. Lấy hoặc tạo preference.
3. Apply từng trường có giá trị.
4. Save.
5. Trả true.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Các bool nullable nghĩa là giữ lựa chọn cũ; type hợp lệ; owner không lấy từ body.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_preferenceService.UpdatePreferenceAsync`, `_logger.LogInformation`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-012"></a>
## NOTIFICATION-012 — Tạo và gửi thông báo

### Ví dụ contract tĩnh

Request POST /api/notifications:

~~~json
{
  "templateCode": "Mẫu minh họa",
  "data": {},
  "type": null,
  "actionCode": null,
  "payload": null,
  "attachments": [],
  "priority": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "content": {
      "pushTitle": null,
      "pushContent": null,
      "pushImageUrl": null,
      "emailSubject": null,
      "emailBody": null,
      "emailImageUrl": null,
      "smsContent": null
    },
    "type": null,
    "status": null,
    "priority": null,
    "isRead": false,
    "readAt": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "data": {},
    "actionCode": null,
    "payload": null,
    "attachments": []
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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/notifications |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:41) — `public async Task<ActionResult<ApiResponse<NotificationResponse>>> CreateNotification( [FromBody] CreateNotificationRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<NotificationResponse>>> CreateNotification( [FromBody] CreateNotificationRequest request)` |
| Schema liên quan | [CreateNotificationRequest](#schema-createnotificationrequest), [NotificationResponse](#schema-notificationresponse), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [CreateNotificationRequest](#schema-createnotificationrequest)

### Response

Thành công trả envelope chứa [NotificationResponse](#schema-notificationresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Map attachments.
3. Render template hoặc fallback.
4. Create notification và Save.
5. Resolve kênh từ template/preference/user.
6. Dispatch và ghi log.
7. Trả NotificationResponse.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- UserId từ session; TemplateCode/Data bắt buộc; template không thấy hiện dùng fallback in-app; priority mặc địnhNormal; expiry72giờ.
- Lưu notification rồi dispatch trực tiếp; crash trước gửi hoặc trước log success có thể mất/gửi trùng.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_notificationService.CreateNotificationAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Ghi delivery job trong cùng transaction tạo notification; claim từng kênh bằng lease, idempotency theo notificationId/channel, retry hữu hạn và trạng thái thất bại rõ.

<a id="NOTIFICATION-013"></a>
## NOTIFICATION-013 — Xem trước thông báo

### Ví dụ contract tĩnh

Request POST /api/notifications/preview:

~~~json
{
  "templateCode": "Mẫu minh họa",
  "data": {}
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "pushTitle": null,
    "pushContent": null,
    "emailSubject": null,
    "emailBody": null,
    "smsContent": null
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
| HTTP/event/job | POST /api/notifications/preview |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:69) — `public async Task<ActionResult<ApiResponse<NotificationPreview>>> Preview( [FromBody] PreviewNotificationRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<NotificationPreview>>> Preview( [FromBody] PreviewNotificationRequest request)` |
| Schema liên quan | [NotificationPreview](#schema-notificationpreview), [PreviewNotificationRequest](#schema-previewnotificationrequest), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [PreviewNotificationRequest](#schema-previewnotificationrequest)

### Response

Thành công trả envelope chứa [NotificationPreview](#schema-notificationpreview), [PreviewNotificationRequest](#schema-previewnotificationrequest), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tìm template theo code.
2. Render với Data.
3. Trả PushTitle/PushContent/EmailSubject/EmailBody/SmsContent.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Template tồn tại/active; không ghi notification và không gửi provider.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_notificationService.PreviewNotificationAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-014"></a>
## NOTIFICATION-014 — Lên lịch thông báo

### Ví dụ contract tĩnh

Request POST /api/notifications/schedule:

~~~json
{
  "templateCode": "Mẫu minh họa",
  "data": {},
  "type": null,
  "actionCode": null,
  "payload": null,
  "attachments": [],
  "scheduledAt": "2026-10-01T12:00:00Z"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | POST /api/notifications/schedule |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:80) — `public async Task<ActionResult<ApiResponse<Guid>>> ScheduleNotification( [FromBody] ScheduleNotificationRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<Guid>>> ScheduleNotification( [FromBody] ScheduleNotificationRequest request)` |
| Schema liên quan | [ScheduleNotificationRequest](#schema-schedulenotificationrequest), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [ScheduleNotificationRequest](#schema-schedulenotificationrequest)

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Validate thời gian và template.
3. Render snapshot.
4. Clone data và lưu action/payload/attachments.
5. Tạo ScheduledNotification.
6. Save.
7. Trả scheduleId.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- ScheduledAt>UTCnow; template tồn tại/active; lưu content snapshot, timezoneUTC; retry budget model3.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_notificationService.ScheduleNotificationAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-015"></a>
## NOTIFICATION-015 — Hủy lịch thông báo

### Ví dụ contract tĩnh

Request DELETE /api/notifications/schedule/{scheduleId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | DELETE /api/notifications/schedule/{scheduleId:guid} |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:107) — `public async Task<ActionResult<ApiResponse<bool>>> CancelScheduled(Guid scheduleId)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> CancelScheduled(Guid scheduleId)` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Route: scheduleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Tìm schedule theoID/owner.
3. Cancel domain.
4. Save.
5. Trả true.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Chỉ schedule của actor; không thấy404; thao tác hủy không được thắng sau job đã gửi.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_notificationService.CancelScheduledNotificationAsync`, `ApiProblem.Result`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-016"></a>
## NOTIFICATION-016 — Liệt kê thông báo cá nhân

### Ví dụ contract tĩnh

Request GET /api/notifications: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "content": {
      "pushTitle": null,
      "pushContent": null,
      "pushImageUrl": null,
      "emailSubject": null,
      "emailBody": null,
      "emailImageUrl": null,
      "smsContent": null
    },
    "type": null,
    "status": null,
    "priority": null,
    "isRead": false,
    "readAt": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "data": {},
    "actionCode": null,
    "payload": null,
    "attachments": []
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
| HTTP/event/job | GET /api/notifications |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:129) — `public async Task<ActionResult<ApiResponse<PagedResult<NotificationResponse>>>> GetUserNotifications( [FromQuery] bool? isRead = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<PagedResult<NotificationResponse>>>> GetUserNotifications( [FromQuery] bool? isRead = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)` |
| Schema liên quan | [NotificationResponse](#schema-notificationresponse), [ApiResponse](#schema-apiresponse), [PagedResult](#schema-pagedresult) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [NotificationResponse](#schema-notificationresponse), [ApiResponse](#schema-apiresponse), [PagedResult](#schema-pagedresult); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Query owner và isRead.
3. Count/paging.
4. MapToResponse.
5. Trả PagedResult.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- isRead optional; page1/pageSize20; owner predicate bắt buộc trước Count/ToList.
- pageSize nhận trực tiếp vào Take; page chưa được validate giới hạn trên và có nguy cơ overflow phép nhân.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `query.Where`, `query.CountAsync`, `Math.Max`, `items.Select`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Validate page>=1 và pageSize 1..100 trước query; sort CreatedAt rồi Id ổn định; invalid enum trả 400 thay bỏ qua filter.

<a id="NOTIFICATION-017"></a>
## NOTIFICATION-017 — Đánh dấu đã đọc

### Ví dụ contract tĩnh

Request PUT /api/notifications/{notificationId:guid}/read:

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
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | PUT /api/notifications/{notificationId:guid}/read |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:163) — `public async Task<ActionResult<ApiResponse<bool>>> MarkAsRead(Guid notificationId)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> MarkAsRead(Guid notificationId)` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Route: notificationId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Tải notification owner.
3. MarkAsRead.
4. Save.
5. NotifyNotificationReadAsync.
6. Trả true.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Tìm theo notificationId+UserId; không tồn tại404; marking read giữ actor scope; SignalR chỉ là đồng bộ UI.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_notificationService.MarkAsReadAsync`, `ApiProblem.Result`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-018"></a>
## NOTIFICATION-018 — Thống kê thông báo cá nhân

### Ví dụ contract tĩnh

Request GET /api/notifications/stats: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "totalNotifications": 1,
    "unreadCount": 1,
    "sentCount": 1,
    "failedCount": 1,
    "byType": {},
    "byStatus": {}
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
| HTTP/event/job | GET /api/notifications/stats |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:186) — `public async Task<ActionResult<ApiResponse<NotificationStatsResponse>>> GetStats()` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<NotificationStatsResponse>>> GetStats()` |
| Schema liên quan | [NotificationStatsResponse](#schema-notificationstatsresponse), [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [NotificationStatsResponse](#schema-notificationstatsresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. Lọc owner.
3. Count theo trạng thái.
4. Group type và status.
5. Trả stats.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Đếm total,unread,sent,failed và group type/status; hiện nhiều query riêng không cùng snapshot.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `Notifications.Where`, `baseQuery.CountAsync`, `g.Count`, `Key.ToString`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-019"></a>
## NOTIFICATION-019 — Tìm và lọc thông báo

### Ví dụ contract tĩnh

Request GET /api/notifications/query: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | GET /api/notifications/query |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationQueryController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:33) — `public async Task<ActionResult<ApiResponse<PagedResult<NotificationQueryItem>>>> GetNotifications( [FromQuery] string? search = null, [FromQuery] bool? isRead = null, [FromQuery] string? type = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<PagedResult<NotificationQueryItem>>>> GetNotifications( [FromQuery] string? search = null, [FromQuery] bool? isRead = null, [FromQuery] string? type = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)` |
| Schema liên quan | [NotificationQueryItem](#schema-notificationqueryitem), [ApiResponse](#schema-apiresponse), [PagedResult](#schema-pagedresult) |

### Request

Body/query model: [NotificationQueryItem](#schema-notificationqueryitem)

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse), [PagedResult](#schema-pagedresult); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Lọc owner.
3. Áp search/read/type.
4. Count.
5. Sort CreatedAt giảm dần,paging,projection.
6. Trả PagedResult.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- search dùng PostgreSQL ILike trên push title/content; isRead và type optional; page mặc định1/pageSize20. Đích validate pageSize1..100.
- pageSize nhận trực tiếp vào Take; page chưa được validate giới hạn trên và có nguy cơ overflow phép nhân.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `string.IsNullOrWhiteSpace`, `query.Where`, `Functions.ILike`, `query.CountAsync`, `Math.Max`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Validate page>=1 và pageSize 1..100 trước query; sort CreatedAt rồi Id ổn định; invalid enum trả 400 thay bỏ qua filter.

<a id="NOTIFICATION-020"></a>
## NOTIFICATION-020 — Đếm thông báo chưa đọc

### Ví dụ contract tĩnh

Request GET /api/notifications/query/unread-count: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | GET /api/notifications/query/unread-count |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [NotificationQueryController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:96) — `public async Task<ActionResult<ApiResponse<int>>> GetUnreadCount()` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<int>>> GetUnreadCount()` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. CountAsync owner và !IsRead.
3. Trả số đếm.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Đếm chưa đọc theo owner; response int.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-021"></a>
## NOTIFICATION-021 — Đăng ký token thiết bị

### Ví dụ contract tĩnh

Request POST /api/device-tokens:

~~~json
{
  "token": "Mẫu minh họa",
  "deviceType": null,
  "platform": "Mẫu minh họa",
  "appVersion": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/device-tokens |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [DeviceTokensController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:36) — `public async Task<ActionResult<ApiResponse<bool>>> RegisterToken([FromBody] RegisterDeviceTokenRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> RegisterToken([FromBody] RegisterDeviceTokenRequest request)` |
| Schema liên quan | [RegisterDeviceTokenRequest](#schema-registerdevicetokenrequest), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [RegisterDeviceTokenRequest](#schema-registerdevicetokenrequest)

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. Tìm token.
3. Token của mình cập nhật lastUsed/reactivate; token mới Create.
4. Save.
5. Trả true.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Token là duy nhất; owner từ claims. Policy đích: token của user khác trả409, không tự gán/revive owner khác.
- Khi token đã tồn tại, controller chỉ UpdateLastUsed/Reactivate; comment nói đổi owner nhưng không đổi UserId hoặc kiểm tra owner cũ.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `existingToken.UpdateLastUsed`, `existingToken.Reactivate`, `UserDeviceTokens.Add`, `UserDeviceToken.Create`, `_context.SaveChangesAsync`, `_logger.LogInformation`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chọn policy: token thuộc user khác trả 409 DEVICE_TOKEN_OWNERSHIP_CONFLICT; yêu cầu logout/deactivate owner cũ trước đăng ký; không hồi sinh token của người khác.

<a id="NOTIFICATION-022"></a>
## NOTIFICATION-022 — Vô hiệu hóa token thiết bị

### Ví dụ contract tĩnh

Request DELETE /api/device-tokens/{token}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | DELETE /api/device-tokens/{token} |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [DeviceTokensController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:80) — `public async Task<ActionResult<ApiResponse<bool>>> DeactivateToken(string token)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> DeactivateToken(string token)` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Route: token: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. Tìm token theo token+UserId.
3. Deactivate và save.
4. Trả true.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Chỉ token thuộc user; không tồn tại trả404; soft deactivate.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `deviceToken.Deactivate`, `_context.SaveChangesAsync`, `_logger.LogInformation`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-023"></a>
## NOTIFICATION-023 — Liệt kê token thiết bị

### Ví dụ contract tĩnh

Request GET /api/device-tokens: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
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
| HTTP/event/job | GET /api/device-tokens |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [DeviceTokensController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:106) — `public async Task<ActionResult<ApiResponse<List<object>>>> GetUserTokens()` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<object>>>> GetUserTokens()` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user.
2. Query active tokens AsNoTracking.
3. Project metadata.
4. Trả danh sách.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Lọc UserId và IsActive; trả Id,Token,DeviceType,Platform,AppVersion,LastUsedAt.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NOTIFICATION-024"></a>
## NOTIFICATION-024 — Gửi email qua Brevo

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [EmailService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs:26) — `public async Task SendEmailAsync(string to, string subject, string body, List<EmailAttachment>? attachments = null)` |
| Chữ ký | `public async Task SendEmailAsync(string to, string subject, string body, List<EmailAttachment>? attachments = null)` |
| Schema liên quan | [EmailAttachment](#schema-emailattachment) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve email người nhận từ dữ liệu user.
2. Dựng request sender/to/subject/body.
3. Gắn API key từ cấu hình.
4. Gửi HTTP tới Brevo.
5. Chỉ ghi delivered/sent theo kết quả xác nhận.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Adapter tồn tại; delivery orchestration không có hàng đợi bền vững, snapshot audit không gửi email thật.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Test với fake HTTP response200/429/5xx/timeout; không log PII/body/api key; retry theo delivery job, không gửi trong DB transaction.

<a id="NOTIFICATION-025"></a>
## NOTIFICATION-025 — Gửi SMS thực

### Ví dụ contract tĩnh

Request Adapter nội bộ; không public send SMS:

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
| HTTP/event/job | Adapter nội bộ; không public send SMS |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [SmsService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Sms/SmsService.cs:26) — `Task SendSmsAsync(string phoneNumber, string message)` |
| Chữ ký | `Task SendSmsAsync(string phoneNumber, string message)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra số điện thoại/consent.
2. Tạo delivery có correlation.
3. Gửi provider SMS thật đã cấu hình.
4. Ghi kết quả hoặc thất bại để retry.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- SmsService chỉ mô phỏng bằng Telegram/log; không gửi SMS đến phoneNumber thực.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Infrastructure/Sms/SmsService.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Đánh trạng thái Simulation ở dev; production fail closed nếu kênh SMS được bật mà thiếu adapter; dùng interface hiện có, tránh báo Success khi chỉ log.

<a id="NOTIFICATION-026"></a>
## NOTIFICATION-026 — Gửi push FCM và vô hiệu token lỗi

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
| Điểm vào | [FcmService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/PushNotification/FcmService.cs:290) — `public async Task<PushNotificationResult> SendAsync( List<string> tokens, string title, string body, IDictionary<string, string>? data = null, DomainNotificationPriority priority = DomainNotificationPriority.Normal, int ttlHours = 72, string? collapseKey = null)` |
| Chữ ký | `public async Task<PushNotificationResult> SendAsync( List<string> tokens, string title, string body, IDictionary<string, string>? data = null, DomainNotificationPriority priority = DomainNotificationPriority.Normal, int ttlHours = 72, string? collapseKey = null)` |
| Schema liên quan | [PushNotificationResult](#schema-pushnotificationresult) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc active tokens theo user và device type.
2. Gửi batch push chứa title/content/data.
3. Tổng hợp success/failure/invalid tokens.
4. Deactivate token invalid.
5. Ghi delivery result theo token/kênh.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Adapter FCM có; chưa có kết quả sandbox hiện tại và retry cho partial failure chưa được chứng minh.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Infrastructure/PushNotification/FcmService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Test invalid token, partial success và credentials thiếu; không báo cả batch thành công nếu chỉ một token thành công; không xuất token vào log.

<a id="NOTIFICATION-027"></a>
## NOTIFICATION-027 — Worker gửi thông báo theo lịch

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [ScheduledNotificationWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Workers/ScheduledNotificationWorker.cs:62) — `private async Task ProcessScheduledNotificationsAsync(CancellationToken cancellationToken)` |
| Chữ ký | `private async Task ProcessScheduledNotificationsAsync(CancellationToken cancellationToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Chọn Pending đến hạn bằng DB clock.
2. Claim batch tối đa100 bằng lease atomic.
3. Tạo notification duy nhất theo ScheduleId, giữ content/action/payload/attachments snapshot.
4. Gửi qua delivery queue.
5. Cập nhật schedule khi result đã lưu.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Hiện SELECT Pending rồi gửi; nhiều replica có thể tạo notification trùng; action/payload/attachments được giấu trong Data khi schedule nhưng SendScheduledNotificationAsync không map lại vào trường đích.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Workers/ScheduledNotificationWorker.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm unique ScheduleId cho notification, claim SKIP LOCKED/lease; lấy metadata snapshot đúng cột; test2worker, crash sau gửi và hủy đồng thời; giữ retry count thay đánh Failed vĩnh viễn sau một lỗi.

<a id="NOTIFICATION-028"></a>
## NOTIFICATION-028 — Tiếp nhận generic notification qua RabbitMQ

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [GenericNotificationWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Workers/GenericNotificationWorker.cs:84) — `private async Task HandleMessageAsync( IChannel channel, BasicDeliverEventArgs ea, CancellationToken cancellationToken)` |
| Chữ ký | `private async Task HandleMessageAsync( IChannel channel, BasicDeliverEventArgs ea, CancellationToken cancellationToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Deserialize message.
2. Xác minh messageId,target,template và schema version.
3. Inbox dedup.
4. Ghi notification/delivery durable.
5. ACK sau commit; retry/DLQ cho failure.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Hiện không có inbox dedup trong handler; lỗi BasicNack requeue:false, queue chưa khai báo DLX nên có thể mất message.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Notification/Workers/GenericNotificationWorker.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm messageId/schemaVersion, inbox unique và delivery job; configure retry/DLQ, giữ poison message để vận hành; test delivery lặp và outage lúc startup.

## Phụ lục schema DTO/model

<a id="schema-apiresponse"></a>
### ApiResponse

Nguồn: [production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:8](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:8). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `success` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `T?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `errorCode` | `int?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `message` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `timestamp` | `DateTime` | không có required explicit; default `DateTime.UtcNow` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-createnotificationrequest"></a>
### CreateNotificationRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:8](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:8). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `templateCode` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `Dictionary<string, object>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `type` | `NotificationType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `actionCode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `payload` | `Dictionary<string, object>?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `attachments` | `List<NotificationAttachmentDto>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `priority` | `NotificationPriority` | không có required explicit; default `NotificationPriority.Normal` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-createtemplaterequest"></a>
### CreateTemplateRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:291](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:291). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `code` | `string` | không có required explicit; default `string.Empty` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `name` | `string` | không có required explicit; default `string.Empty` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isPushEnabled` | `bool` | không có required explicit; default `true` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isEmailEnabled` | `bool` | không có required explicit; default `false` | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `isSmsEnabled` | `bool` | không có required explicit; default `false` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-createtemplateversionrequest"></a>
### CreateTemplateVersionRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:308](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:308). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `pushTitle` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pushContent` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pushImageUrl` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `emailSubject` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `emailHtmlContent` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `emailInlineImageUrl` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `smsTextContent` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `variables` | `List<string>?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `language` | `string?` | nullable; default `"vi"` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-emailattachment"></a>
### EmailAttachment

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Application/Interfaces/IEmailService.cs:14](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Application/Interfaces/IEmailService.cs:14). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `fileName` | `string` | không có required explicit; default `string.Empty` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `contentType` | `string` | không có required explicit; default `string.Empty` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `content` | `byte[]` | không có required explicit; default `Array.Empty<byte>()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-internalnotificationrequest"></a>
### InternalNotificationRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs:41](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs:41). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `userId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `payload` | `object` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-notificationpreferenceresponse"></a>
### NotificationPreferenceResponse

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:65](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:65). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `notificationType` | `NotificationType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `enableApp` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `enableWeb` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `enableEmail` | `bool` | không có required explicit | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |

<a id="schema-notificationpreview"></a>
### NotificationPreview

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Application/Services/INotificationService.cs:55](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Application/Services/INotificationService.cs:55). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `pushTitle` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pushContent` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `emailSubject` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `emailBody` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `smsContent` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-notificationqueryitem"></a>
### NotificationQueryItem

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:86](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:86). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `title` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `content` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `imageUrl` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `type` | `NotificationType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `status` | `NotificationStatus` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isRead` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `actionCode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `createdAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-notificationresponse"></a>
### NotificationResponse

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:33](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:33). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `content` | `NotificationContentDto` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `type` | `NotificationType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `status` | `NotificationStatus` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `priority` | `NotificationPriority` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isRead` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `readAt` | `DateTime?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `createdAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `Dictionary<string, object>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `actionCode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `payload` | `Dictionary<string, object>?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `attachments` | `List<NotificationAttachmentDto>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-notificationstatsresponse"></a>
### NotificationStatsResponse

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:73](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:73). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `totalNotifications` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `unreadCount` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sentCount` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `failedCount` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `byType` | `Dictionary<string, int>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `byStatus` | `Dictionary<string, int>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-pagedresult"></a>
### PagedResult

Nguồn: [production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `items` | `IReadOnlyList<T>` | không có required explicit; default `Array.Empty<T>()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `totalCount` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageNumber` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageSize` | `int` | không có required explicit | Mặc định20; giới hạn đích1..100. |

<a id="schema-previewnotificationrequest"></a>
### PreviewNotificationRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:274](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:274). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `templateCode` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `Dictionary<string, object>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-pushnotificationresult"></a>
### PushNotificationResult

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Application/Interfaces/IPushNotificationService.cs:37](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Application/Interfaces/IPushNotificationService.cs:37). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `successCount` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `failureCount` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `invalidTokens` | `List<string>` | không có required explicit; default `new()` | Dữ liệu nhạy cảm; không ghi log; validate owner và hạn dùng. |

<a id="schema-registerdevicetokenrequest"></a>
### RegisterDeviceTokenRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:49](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:49). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `token` | `string` | required | Dữ liệu nhạy cảm; không ghi log; validate owner và hạn dùng. |
| `deviceType` | `DeviceType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `platform` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `appVersion` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-schedulenotificationrequest"></a>
### ScheduleNotificationRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:22](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:22). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `templateCode` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `Dictionary<string, object>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `type` | `NotificationType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `actionCode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `payload` | `Dictionary<string, object>?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `attachments` | `List<NotificationAttachmentDto>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `scheduledAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |

<a id="schema-templatedetaildto"></a>
### TemplateDetailDto

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:270](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:270). Kế thừa đầy đủ trường của `TemplateDto`. Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `versions` | `List<TemplateVersionDto>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-templatedto"></a>
### TemplateDto

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:258](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:258). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `code` | `string` | không có required explicit; default `string.Empty` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `name` | `string` | không có required explicit; default `string.Empty` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `currentVersion` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isActive` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isPushEnabled` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isEmailEnabled` | `bool` | không có required explicit | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `isSmsEnabled` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-templateversiondto"></a>
### TemplateVersionDto

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:275](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:275). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `templateId` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `version` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pushTitle` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pushContent` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pushImageUrl` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `emailSubject` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `emailHtmlContent` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `emailInlineImageUrl` | `string?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `smsTextContent` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `variables` | `List<string>?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `language` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-updatepreferencerequest"></a>
### UpdatePreferenceRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:57](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:57). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `notificationType` | `NotificationType` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `enableApp` | `bool?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `enableWeb` | `bool?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `enableEmail` | `bool?` | nullable | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |

<a id="schema-updatetemplaterequest"></a>
### UpdateTemplateRequest

Nguồn: [production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:301](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:301). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `isPushEnabled` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `isEmailEnabled` | `bool` | không có required explicit | Email hợp lệ; giới hạn đích254ký tự; không log rõ. |
| `isSmsEnabled` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
