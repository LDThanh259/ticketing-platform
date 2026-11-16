# UC24-02 — Xem trước nội dung thông báo

## Tóm tắt chức năng

Người dùng đã đăng nhập yêu cầu render nội dung của template để preview. Service tìm template active theo code và render Data thành các trường push/email/SMS; không tạo Notification hay gửi ra channel. Nếu template không tồn tại hoặc inactive, service ném TemplateNotFound.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-02 |
| Tên | Xem trước nội dung thông báo |
| Mô tả | Render trước nội dung template theo dữ liệu request. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client gửi yêu cầu preview. |
| Preconditions | Đã xác thực; có TemplateCode và Data. |
| Postconditions | Trả nội dung preview; database và provider không đổi. |
| Basic flow | 1. Đọc template active theo code. 2. Render nội dung. 3. Trả các field push/email/SMS. |
| Alternative flow | Không có. |
| Exception flow | 404 TemplateNotFound nếu template không tồn tại/inactive; auth/model errors theo pipeline. |
| Business rules | Preview không tạo notification, không dispatch, không lưu log. |
| Non-functional requirements | Read-only; render trong ứng dụng. |

## Sequence diagram

![SEQ-UC24-02 — Xem trước nội dung thông báo](../diagrams/sequence/by-usecase/seq-UC24-02.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-02.drawio)

## Bảng dữ liệu liên quan

### `NotificationTemplates`
PK `Id`; partial unique indexes on (`Code`, `Scope`) WHERE `EventId` IS NULL and (`Code`, `Scope`, `EventId`) WHERE `EventId` IS NOT NULL; indexes `IsActive` and (`Scope`, `EventId`). EventId is a logical Catalog ID without a cross-module FK.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID. |
| `Code` | varchar(100), NOT NULL | Key. |
| `Name` | varchar(200), NOT NULL | Tên. |
| `Scope` | integer, NOT NULL | Enum scope. |
| `EventId` | uuid NULL | Event-specific scope. |
| `CurrentVersion` | integer, NOT NULL | Version hiện tại. |
| `IsActive` | boolean, NOT NULL | Enabled. |
| `IsPushEnabled` | boolean, NOT NULL | Kênh push. |
| `IsEmailEnabled` | boolean, NOT NULL | Kênh email. |
| `IsSmsEnabled` | boolean, NOT NULL | Kênh SMS. |
| `CreatedAt` | timestamptz, NOT NULL | Tạo lúc. |
| `UpdatedAt` | timestamptz NULL | Cập nhật lúc. |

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
| `Variables` | jsonb | Biến hợp lệ. |
| `Language` | varchar(10), NOT NULL | Ngôn ngữ. |
| `CreatedAt` | timestamptz, NOT NULL | Tạo lúc. |

Template service đọc template và version đang render. Không đọc/ghi Notifications hay Logs.

## Mapping hành động người dùng và database

### 1. Xem trước nội dung thông báo

- **Handler:** `NotificationsController.Preview` → `NotificationService.PreviewNotificationAsync`.
- **Access:** `[Authorize]`.
- **Request:** `POST /api/notifications/preview` với TemplateCode và dictionary Data.
- **Response:** 200 `ApiResponse<NotificationPreview>`: PushTitle, PushContent, EmailSubject, EmailBody, SmsContent.
- **Errors:** 404 TemplateNotFound nếu thiếu hoặc inactive; auth/model errors theo pipeline.
- **Database behavior theo thứ tự:** SELECT template và version cần render; render trong ứng dụng. Không insert notification/log, không gọi delivery provider; không có DML để rollback.

SQL tương đương minh họa EF:

```sql
SELECT t.*, v.* FROM "NotificationTemplates" t
JOIN "NotificationTemplateVersions" v
  ON v."TemplateId"=t."Id" AND v."Version"=t."CurrentVersion"
WHERE t."Code"=:code AND t."IsActive"=TRUE;
```
