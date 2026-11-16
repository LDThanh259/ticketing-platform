# UC24-08 — Lưu cấu hình thông báo theo scope

## Tóm tắt chức năng

Caller có permission theo scope lưu channel flags, enabled state và nội dung notification key. Service validate variables/syntax trước DB, rồi tạo hoặc cập nhật NotificationTemplate và thêm một version. SaveChanges lưu metadata/version; service resolve lại cấu hình sau đó để dựng response.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-08 |
| Tên | Lưu cấu hình thông báo theo scope |
| Mô tả | Lưu cấu hình nội dung notification tại system/event scope. |
| Actors | Admin có quyền global hoặc organizer có EventTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Caller lưu thay đổi cấu hình. |
| Preconditions | Đã xác thực; permission đúng scope; EventSpecific thuộc organization; key/scope hợp lệ. |
| Postconditions | Template metadata và content version mới được lưu; response trả cấu hình hiệu lực. |
| Basic flow | 1. Check permission/ownership. 2. Validate key, scope, event, variables, syntax. 3. Tìm template/versions. 4. Tạo/cập nhật template, add version, SaveChanges. 5. Resolve effective config, trả DTO. |
| Alternative flow | Chưa có template thì tạo parent rồi add version; nếu có thì update cờ và thêm version tiếp theo. |
| Exception flow | 401; 403 quyền/event; 400 key/scope/event/content validation; DB/unique error qua middleware. |
| Business rules | Biến phải thuộc catalog key; system key chỉ System; event key không System; EventSpecific cần eventId logic. |
| Non-functional requirements | Service không mở explicit transaction; effective response đọc sau SaveChanges. |

## Sequence diagram

![SEQ-UC24-08 — Lưu cấu hình thông báo theo scope](../diagrams/sequence/by-usecase/seq-UC24-08.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-08.drawio)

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

SaveAsync Include Versions nếu template hiện hữu. Nhánh mới thêm parent và version; nhánh hiện hữu thêm version và update CurrentVersion, IsActive, channel flags, UpdatedAt. Domain Create đặt CurrentVersion=1 rồi AddVersion increment trước khi lưu.

## Mapping hành động người dùng và database

### 1. Lưu cấu hình thông báo theo scope

- **Handler:** `NotificationConfigController.SaveConfig` → `NotificationConfigService.SaveAsync`.
- **Access:** `[Authorize]`; permission theo scope; EventSpecific cần EventTemplates và event thuộc organization header.
- **Request:** `PUT /api/notification-config/config` với Key, Scope, EventId?, Enabled, Language, PushEnabled, EmailEnabled, SmsEnabled, PushTitle/PushContent/PushImageUrl?, EmailSubject/EmailHtmlContent/EmailInlineImageUrl?, SmsTextContent?.
- **Response:** 200 `ApiResponse<NotificationConfigDto>`.
- **Errors:** 401; 403 quyền/event; 400 NotificationKeyUnknown, scope/event validation hoặc NotificationTemplateVariableInvalid; DB/unique error qua middleware.
- **Database behavior theo thứ tự:** Permission/ownership check; validate key/scope/content. SELECT NotificationTemplates Include Versions theo Code/Scope/EventId. Nếu thiếu, tạo template và add version; nếu có, update metadata/channel rồi add version. SaveChanges persist; sau đó query effective fallback/build response. Service không mở explicit transaction; lỗi sau SaveChanges không rollback dữ liệu đã lưu.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "NotificationTemplates"
WHERE "Code"=:key AND "Scope"=:scope
  AND "EventId" IS NOT DISTINCT FROM :event_id LIMIT 1;
-- Tạo parent nếu thiếu; sau đó insert version và cập nhật parent.
INSERT INTO "NotificationTemplateVersions"
 ("Id","TemplateId","Version","PushTitle","PushContent","PushImageUrl",
  "EmailSubject","EmailHtmlContent","EmailInlineImageUrl","SmsTextContent",
  "Variables","Language","CreatedAt")
VALUES (:version_id,:template_id,:version,:push_title,:push_content,:push_image,
        :email_subject,:email_html,:email_image,:sms_text,:variables,:language,:now);
UPDATE "NotificationTemplates"
SET "CurrentVersion"=:version, "IsActive"=:enabled,
    "IsPushEnabled"=:push, "IsEmailEnabled"=:email, "IsSmsEnabled"=:sms,
    "UpdatedAt"=:now
WHERE "Id"=:template_id;
```
