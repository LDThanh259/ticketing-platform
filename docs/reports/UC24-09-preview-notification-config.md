# UC24-09 — Xem trước cấu hình thông báo theo scope

## Tóm tắt chức năng

Caller có permission theo scope preview nội dung hiệu lực cho notification key. Service dựng sample data chỉ từ biến hợp lệ, resolve template theo fallback rồi render; nếu không có cấu hình thì dùng fallback defaults. Đây là luồng read-only, không tạo Notification hay version.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-09 |
| Tên | Xem trước cấu hình thông báo theo scope |
| Mô tả | Render preview cho key tại scope/event mà không lưu. |
| Actors | Admin có quyền global hoặc organizer có EventTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Caller gửi dữ liệu mẫu để preview. |
| Preconditions | Đã xác thực; permission scope hợp lệ; EventSpecific có eventId thuộc organization. |
| Postconditions | Trả nội dung preview; database không đổi. |
| Basic flow | 1. Check permission/event ownership. 2. Validate key/scope/event. 3. Bổ sung sample data, chỉ giữ biến hợp lệ. 4. Resolve template hoặc fallback. 5. Render, trả DTO. |
| Alternative flow | Không có template hiệu lực thì dùng NotificationFallbackDefaults. |
| Exception flow | 401; 403 quyền/event; 400 key/scope/event invalid. |
| Business rules | Data key lạ bị bỏ; biến thiếu nhận giá trị mẫu. |
| Non-functional requirements | Read-only; không persist sample và không gửi provider. |

## Sequence diagram

![SEQ-UC24-09 — Xem trước cấu hình thông báo theo scope](../diagrams/sequence/by-usecase/seq-UC24-09.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-09.drawio)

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

Service đọc template/version của scope và fallback chain để render; không ghi.

## Mapping hành động người dùng và database

### 1. Xem trước cấu hình thông báo theo scope

- **Handler:** `NotificationConfigController.Preview` → `NotificationConfigService.PreviewAsync`.
- **Access:** `[Authorize]`; permission theo scope; EventSpecific xác nhận event owner.
- **Request:** `POST /api/notification-config/config/preview` với Key, Scope, EventId? và Data? dictionary.
- **Response:** 200 `ApiResponse<NotificationConfigPreviewDto>` gồm nội dung push/email/SMS.
- **Errors:** 401; 403 thiếu quyền/event; 400 key/scope/event invalid.
- **Database behavior theo thứ tự:** Check permission/ownership, validate key/scope, dựng sample data, SELECT effective template/version theo fallback, render hoặc fallback trong memory. Không có DML, không gọi delivery provider.

SQL tương đương minh họa EF:

```sql
SELECT t.*, v.* FROM "NotificationTemplates" t
LEFT JOIN "NotificationTemplateVersions" v ON v."TemplateId"=t."Id"
WHERE t."Code"=:key AND t."Scope"=:scope
  AND t."EventId" IS NOT DISTINCT FROM :event_id;
-- Không có template hiệu lực: fallback render trong ứng dụng.
```
