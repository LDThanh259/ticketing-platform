# Notification — Templates and configuration

## Chức năng

1. Quản lý system notification templates and versions (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:41-245`).
2. Read/write scoped notification configuration (system/event default/event specific) (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:55-137`).
3. Internal SignalR fanout request (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs:23-46`).

Template là định nghĩa system có mã ổn định; nội dung từng ngôn ngữ/channel lưu thành version riêng. Tạo template chỉ bật/tắt channel và tạo metadata; nội dung push/email/SMS được thêm bằng version append-only. Scoped config là lớp override theo system → event default → event specific: GET trả cả cấu hình tại scope được chọn, nguồn effective và tầng đang kế thừa; PUT lưu đúng scope; preview render bằng biến mẫu mà không gửi notification (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:104-245`; `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:99-137`; `production/backend/src/Modules/Ticketing.Notification/Application/Services/NotificationConfigContracts.cs:52-95`).

## Endpoints

### Templates (`/api/notification-templates`)

| Method / path | Handler; request → response | Ghi/lỗi |
|---|---|---|
| GET `/api/notification-templates` | `GetAll`; system templates list (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:41-62`). | Read-only; filters Scope=System and EventId null. |
| GET `/api/notification-templates/{id}` | `GetById`; template + versions (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:64-82`). | 404 absent/out-of-scope. |
| GET `/api/notification-templates/by-code/{code}` | `GetByCode`; template + versions (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:84-102`). | 404 absent/out-of-scope. |
| POST `/api/notification-templates` | `Create`; body `{code,name,isPushEnabled?,isEmailEnabled?,isSmsEnabled?}`; push mặc định enabled, email/SMS mặc định disabled; trả 201 template DTO (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:104-143,346-354`). | 409 nếu đã có system template cùng code; INSERT template system không gắn event; log ghi mã template vừa tạo. |
| PUT `/api/notification-templates/{id}` | `Update`; body gồm ba cờ push/email/SMS enable; response `{true}` khi cập nhật xong (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:145-163,356-361`). | 404 nếu không phải template system đang quản lý; UPDATE trạng thái bật/tắt channel và updated time. |
| GET `/api/notification-templates/{id}/versions` | `GetVersions`; version list (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:165-187`). | 404 if no system template. |
| GET `/api/notification-templates/{id}/versions/{versionId}` | `GetVersion`; version detail (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:189-215`). | 404 if not belonging to template. |
| POST `/api/notification-templates/{id}/versions` | `CreateVersion`; body có nội dung `PushTitle`, `PushContent`, `PushImageUrl`, `EmailSubject`, `EmailHtmlContent`, `EmailInlineImageUrl`, `SmsTextContent`, danh sách `Variables` và `Language` (mặc định `vi`); trả version DTO mới (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:217-279,363-374`). | 404 nếu template không tồn tại/không thuộc system scope; nội dung/placeholder sai bị validation từ chối. Transaction khóa row template, chọn version lớn nhất + 1, INSERT version và cập nhật `CurrentVersion` cùng transaction để không lệch con trỏ khi có hai request đồng thời (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:230-272`). |

### Scoped configuration (`/api/notification-config`)

| Method / path | Handler; input → response | Permission/error / mutation |
|---|---|---|
| GET `/api/notification-config/keys` | `GetKeys`; key groups + capabilities (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:55-78`). | Capability check for system/event-default/event; otherwise 403. |
| GET `/api/notification-config/events` | `GetEvents`; organizer event list (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:80-97`). | Requires event-config capability; otherwise 403. |
| GET `/api/notification-config/config?key=&scope=&eventId=` | `GetConfig`; query chọn notification key, scope và event nếu cần; trả key/display name, biến hợp lệ, config riêng tại scope, effective source/inheritance, suppression state và preview (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:99-110`; DTO `production/backend/src/Modules/Ticketing.Notification/Application/Services/NotificationConfigContracts.cs:52-66`). | `EnsureScopeAllowedAsync` kiểm tra capability và event ownership. Read-only; nếu scope chưa có config riêng, response chỉ rõ config đang kế thừa từ scope nào. |
| PUT `/api/notification-config/config` | `SaveConfig`; body `{key,scope,eventId?,enabled,language,pushEnabled,emailEnabled,smsEnabled,pushTitle,pushContent,pushImageUrl,emailSubject,emailHtmlContent,emailInlineImageUrl,smsTextContent}`; trả normalized/effective config DTO (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:112-126`; request `production/backend/src/Modules/Ticketing.Notification/Application/Services/NotificationConfigContracts.cs:69-86`). | Controller kiểm tra capability và event scope trước service. Service xác minh key/scope, placeholder/variables và nội dung; sau đó insert/update config cho scope được chọn. Không sửa nội dung ở scope cha. |
| POST `/api/notification-config/config/preview` | `Preview`; body `{key,scope,eventId?,data?}`; `data` map biến thành chuỗi, nếu thiếu backend tạo sample; trả nội dung render theo channel (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:128-137`; request `production/backend/src/Modules/Ticketing.Notification/Application/Services/NotificationConfigContracts.cs:88-95`). | Scope authorization giống GET/PUT; render-only, không INSERT/UPDATE hoặc gửi ra provider. |

### Internal delivery

| Method / path | Handler; request → response | Access / side effect |
|---|---|---|
| POST `/api/internal/signalr/send` | `Send`; body chọn target hub/user và payload message; trả kết quả gửi/accepted (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs:23-46`). | Chỉ internal service authorization. Đẩy message tới kết nối SignalR đang hoạt động; không ghi lịch sử/DB trong action này và không bảo đảm client đang online đã nhận nếu không có ack phía client. |

## Luồng và schema

Template controller gọi INotificationDbContext: query/map DTO; create dựng entity system-scoped và SaveChanges; add-version khóa parent row, lấy max version, thêm version, cập nhật CurrentVersion rồi commit (TemplatesController.cs:107-142,230-272). Scoped-config controller kiểm tra caller và org/event qua Identity/Catalog, rồi gọi INotificationConfigService (NotificationConfigController.cs:55-137). Service validate variables, resolve inheritance và save selected settings (NotificationConfigService.cs:57-95,203-223).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **NotificationTemplates** | Id UUID; Code varchar(100); Name varchar(200); Scope enum lưu chuỗi; EventId UUID?; CurrentVersion integer; IsActive bool; IsPushEnabled, IsEmailEnabled, IsSmsEnabled bool; CreatedAt timestamptz; UpdatedAt timestamptz? | PK Id; unique (Code,Scope) khi system scope/EventId null; unique (Code,Scope,EventId) khi event scope; indexes IsActive và (Scope,EventId) (NotificationTemplateConfiguration.cs:10-46; NotificationTemplate.cs:25-39). |
| **NotificationTemplateVersions** | Id, TemplateId UUID; Version integer; PushTitle varchar(500)?; PushContent varchar(2000)?; PushImageUrl varchar(1000)?; EmailSubject varchar(500)?; EmailHtmlContent text?; EmailInlineImageUrl varchar(1000)?; SmsTextContent varchar(500)?; Variables jsonb (list string); Language varchar(10); CreatedAt timestamptz | PK Id; unique (TemplateId,Version); FK TemplateId tới parent CASCADE; API append-only (NotificationTemplateVersionConfiguration.cs:14-40; TemplatesController.cs:217-245). |
| **Scoped notification config** | Không thể xác định entity/table/columns từ các controller/template EF configurations được kiểm tra | API gọi config service, nhưng storage mapping/SQL không có trong module evidence này; không tự suy ra cấu trúc (NotificationConfigController.cs:14-20,112-137). |

EventId là ID Catalog được truyền sang config/template; không có FK cross-context được khai báo ở template mapping. SignalR internal delivery route chuyển fanout service; không tạo template row.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    NOTIFICATION_TEMPLATES ||--o{ NOTIFICATION_TEMPLATE_VERSIONS : template_id
    NOTIFICATION_TEMPLATES {
        uuid id PK
        string code
        string name
        string scope
        uuid event_id
        int current_version
        bool is_active
        bool is_push_enabled
        bool is_email_enabled
        bool is_sms_enabled
    }
    NOTIFICATION_TEMPLATE_VERSIONS {
        uuid id PK
        uuid template_id FK
        int version
        string push_title
        string push_content
        text email_html_content
        jsonb variables
        string language
    }
```

Template version có FK và unique (TemplateId,Version). `event_id` là ID Catalog không có FK cross-context. Scoped config chưa được vẽ thành bảng vì source controller/service đang kiểm tra không cho biết tên bảng hoặc danh sách cột persistence; xem mục chưa xác minh bên dưới.

### Diễn biến schema qua migrations

Migrations nằm trong production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng template/version. **Sau:** tạo template, version, notification tables cùng indexes/FKs; migration còn chứa các index legacy NotificationUsers/Email/Phone (20260815154109_Initial.cs:14-320). |
| Template scope | **Trước:** template chỉ được khóa/index theo Code và không có event scope. **Sau:** thêm Scope/EventId; đổi sang filtered unique tách system/event template và thêm index (Scope,EventId) (20261004104706_AddNotificationTemplateScopes.cs:14-47). |

### Thay đổi dữ liệu từ API

| Luồng | Bảng/cột ghi | Nguồn giá trị và transaction |
|---|---|---|
| Tạo template | INSERT NotificationTemplates: Code, Name, Scope=System, EventId, channel flags, IsActive, timestamps | Request fields + default/system scope do controller đặt; SaveChanges qua INotificationDbContext (TemplatesController.cs:107-142). |
| Thêm phiên bản template | INSERT NotificationTemplateVersions; UPDATE NotificationTemplates.CurrentVersion | Version = max hiện tại + 1; content/variables/language từ request; parent row lock; save/commit cùng transaction (TemplatesController.cs:230-272). |
| Scoped config | Lệnh lưu settings theo org/event | Gọi config service sau scope/variable validation; bảng/cột và transaction implementation không thể xác minh ở đây (NotificationConfigController.cs:55-137; NotificationConfigService.cs:57-95,203-223). |
| Template/config read và internal fanout | SELECT hoặc gọi fanout service | Không khẳng định ghi DB khi controller không chỉ ra persistence. |

## Thay đổi / transaction / side effect

Create template INSERTs system template then SaveChanges; update changes channel enabled flags; version creation INSERTs immutable version and UPDATEs `CurrentVersion` in one transaction. Config save inserts or updates only the selected key/scope/event, logs key/scope/event/actor; exact storage mapping is behind the config service/adapter. Preview performs render-only computation. Template create/version writes an application log. SignalR send is external realtime side effect; notification provider delivery occurs in workers, not template CRUD (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:107-163,230-275`; `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationConfigController.cs:112-137`).

## Chưa rõ

Template endpoints lack visible authorization attributes in the excerpt; any authorization may be global middleware/policy, but this cannot be asserted from this controller alone. Exact template version payload fields and config column mappings reside in entity configuration/model snapshot. Delivery to external providers is runtime-dependent.


