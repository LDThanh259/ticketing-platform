# UC24-07 — Xem cấu hình thông báo theo scope

## Tóm tắt chức năng

Caller có permission phù hợp đọc cấu hình key tại System, EventDefault hoặc EventSpecific scope. Controller kiểm tra quyền và ownership event; service trả cấu hình riêng cùng cấu hình hiệu lực/kế thừa và preview sample. Data được lưu trong NotificationTemplates và NotificationTemplateVersions.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-07 |
| Tên | Xem cấu hình thông báo theo scope |
| Mô tả | Đọc cấu hình theo key/scope/event và nguồn template đang hiệu lực. |
| Actors | Admin có quyền global hoặc organizer có EventTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Caller chọn key và scope rồi tải cấu hình. |
| Preconditions | Đã xác thực; quyền khớp scope; EventSpecific cần eventId và event thuộc organization header. |
| Postconditions | Trả config riêng/inherited, effective source, suppression và preview nếu có. |
| Basic flow | 1. Kiểm permission và event ownership. 2. Validate key/scope. 3. Đọc config hiện tại và resolve fallback chain. 4. Render preview sample, trả DTO. |
| Alternative flow | Nếu chưa có config riêng, Config=null và response nêu tầng kế thừa. |
| Exception flow | 401; 403 thiếu quyền/event ngoài organization; 400 thiếu eventId hoặc key/scope không hợp lệ; key lạ NotificationKeyUnknown. |
| Business rules | System key chỉ System; event key chỉ EventDefault/EventSpecific. EventId chỉ áp dụng EventSpecific. |
| Non-functional requirements | Đọc Notification data; permission và Catalog ownership kiểm qua contract. |

## Sequence diagram

![SEQ-UC24-07 — Xem cấu hình thông báo theo scope](../diagrams/sequence/by-usecase/seq-UC24-07.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-07.drawio)

## Bảng dữ liệu liên quan

### `NotificationTemplates`

PK `Id`; partial unique indexes (`Code`, `Scope`) WHERE EventId IS NULL and (`Code`, `Scope`, `EventId`) WHERE EventId IS NOT NULL; indexes `IsActive` and (`Scope`, `EventId`). `EventId` là ID logic của Catalog, không có FK cross-module.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID template. |
| `Code` | varchar(100), NOT NULL | Notification key. |
| `Name` | varchar(200), NOT NULL | Tên template. |
| `Scope` | integer, NOT NULL | System/EventDefault/EventSpecific. |
| `EventId` | uuid NULL | Event-specific scope. |
| `CurrentVersion` | integer, NOT NULL | Version hiện tại. |
| `IsActive` | boolean, NOT NULL | Enabled/suppression. |
| `IsPushEnabled` | boolean, NOT NULL | Kênh push. |
| `IsEmailEnabled` | boolean, NOT NULL | Kênh email. |
| `IsSmsEnabled` | boolean, NOT NULL | Kênh SMS. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |
| `UpdatedAt` | timestamptz NULL | Thời điểm cập nhật. |

### `NotificationTemplateVersions`

PK `Id`; FK `TemplateId` → `NotificationTemplates.Id` ON DELETE CASCADE; UNIQUE (`TemplateId`, `Version`).

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | Version ID. |
| `TemplateId` | uuid, NOT NULL, FK | Template cha. |
| `Version` | integer, NOT NULL | Số version. |
| `PushTitle` | varchar(500) | Tiêu đề push. |
| `PushContent` | varchar(2000) | Nội dung push. |
| `PushImageUrl` | varchar(1000) | Ảnh push. |
| `EmailSubject` | varchar(500) | Subject email. |
| `EmailHtmlContent` | text | HTML email. |
| `EmailInlineImageUrl` | varchar(1000) | Ảnh email. |
| `SmsTextContent` | varchar(500) | Nội dung SMS. |
| `Variables` | jsonb | Danh sách biến. |
| `Language` | varchar(10), NOT NULL | Ngôn ngữ. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |

Service load own template Include Versions và các scope trong effective fallback chain; entity materialize đầy đủ. EventId là logical ID, không FK Catalog.

## Mapping hành động người dùng và database

### 1. Xem cấu hình thông báo theo scope

- **Handler:** `NotificationConfigController.GetConfig` → `NotificationConfigService.GetConfigAsync`.
- **Access:** `[Authorize]`; SystemTemplates global cho System; EventDefaultTemplates global cho EventDefault; EventTemplates theo organization và ownership cho EventSpecific.
- **Request:** `GET /api/notification-config/config?key={key}&scope={scope}&eventId={eventId?}`.
- **Response:** 200 `ApiResponse<NotificationConfigDto>` gồm Config, CanManage, EffectiveSource, InheritedFrom, EffectiveSuppressed, Preview.
- **Errors:** 401; 403 thiếu quyền/ngoài organization; 400 nếu EventSpecific thiếu eventId hoặc key/scope sai; NotificationKeyUnknown nếu key không tồn tại.
- **Database behavior theo thứ tự:** Permission check; EventSpecific còn đọc Catalog để đối chiếu organization owner. Validate key/scope; SELECT own template Include Versions; đọc các tầng fallback rồi render sample. Không ghi Notification DB.

SQL tương đương minh họa EF; fallback có thể cần thêm SELECT:

```sql
SELECT t.*, v.* FROM "NotificationTemplates" t
LEFT JOIN "NotificationTemplateVersions" v ON v."TemplateId"=t."Id"
WHERE t."Code"=:key AND t."Scope"=:scope
  AND t."EventId" IS NOT DISTINCT FROM :event_id;
-- Resolve các tầng kế thừa bằng cùng key và scope/event tương ứng.
```
