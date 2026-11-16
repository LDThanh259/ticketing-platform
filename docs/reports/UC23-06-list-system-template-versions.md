# UC23-06 — Xem lịch sử phiên bản template

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates xem versions của system template. Handler trước hết kiểm tra template ID thuộc System scope, sau đó lấy versions theo TemplateId sắp xếp Version giảm dần. Không tìm template phù hợp thì trả 404; chỉ đọc.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-06 |
| Tên | Xem lịch sử phiên bản template |
| Mô tả | Liệt kê lịch sử nội dung version theo template ID. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên mở lịch sử template. |
| Preconditions | Đã xác thực và có permission SystemTemplates. |
| Postconditions | Trả list versions giảm dần; database không đổi. |
| Basic flow | 1. Kiểm tra template ID trong System scope, EventId null. 2. Query versions theo TemplateId. 3. Sort Version giảm dần và map DTO. |
| Alternative flow | Template hợp lệ nhưng chưa có version thì trả list rỗng. |
| Exception flow | 403 thiếu permission; 404 template không tồn tại hoặc thuộc scope khác. |
| Business rules | Không trả version chỉ dựa trên template ID nếu parent không thuộc System scope. |
| Non-functional requirements | AsNoTracking; projection chỉ fields response. |

## Sequence diagram

![SEQ-UC23-06 — Xem lịch sử phiên bản template](../diagrams/sequence/by-usecase/seq-UC23-06.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-06.drawio)

## Bảng dữ liệu liên quan

### `NotificationTemplates`

Dùng EXISTS/Any filter theo `Id`, `Scope`, `EventId`; không materialize full template.

### `NotificationTemplates`

Template hệ thống. PK `Id`; `Code` + `Scope` unique khi `EventId` IS NULL (partial index `IX_NotificationTemplates_Code_Scope_System`). Partial unique `IX_NotificationTemplates_Code_Scope_Event` trên (`Code`, `Scope`, `EventId`) khi EventId khác null. Có index `IsActive` và (`Scope`, `EventId`). `NotificationTemplateVersions.TemplateId` tham chiếu `Id` với ON DELETE CASCADE.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID template. |
| `Code` | varchar(100), NOT NULL | Notification key. |
| `Name` | varchar(200), NOT NULL | Tên template. |
| `Scope` | integer, NOT NULL | Enum scope. |
| `EventId` | uuid NULL | Event-specific scope; không có FK tới Catalog. |
| `CurrentVersion` | integer, NOT NULL | Version đang hiệu lực. |
| `IsActive` | boolean, NOT NULL | Trạng thái template. |
| `IsPushEnabled` | boolean, NOT NULL | Kênh push. |
| `IsEmailEnabled` | boolean, NOT NULL | Kênh email. |
| `IsSmsEnabled` | boolean, NOT NULL | Kênh SMS. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |
| `UpdatedAt` | timestamptz NULL | Thời điểm cập nhật. |

### `NotificationTemplateVersions`

Projection đọc `Id`, `TemplateId`, `Version`, các trường content, `Variables`, `Language`; không project `CreatedAt`.

### `NotificationTemplateVersions`

Lưu snapshot nội dung của từng version. PK `Id`; FK `TemplateId` → `NotificationTemplates.Id` ON DELETE CASCADE; UNIQUE (`TemplateId`, `Version`).

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID version. |
| `TemplateId` | uuid, NOT NULL, FK | Template cha. |
| `Version` | integer, NOT NULL | Số version tăng dần trong template. |
| `PushTitle` | varchar(500) | Tiêu đề push. |
| `PushContent` | varchar(2000) | Nội dung push. |
| `PushImageUrl` | varchar(1000) | Ảnh push. |
| `EmailSubject` | varchar(500) | Subject email. |
| `EmailHtmlContent` | text | HTML email. |
| `EmailInlineImageUrl` | varchar(1000) | Ảnh email. |
| `SmsTextContent` | varchar(500) | Nội dung SMS. |
| `Variables` | jsonb | Danh sách biến hợp lệ. |
| `Language` | varchar(10), NOT NULL | Ngôn ngữ. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo version. |

## Mapping hành động người dùng và database

### 1. Xem lịch sử phiên bản template

- **Handler:** `TemplatesController.GetVersions`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `GET /api/notification-templates/{id:guid}/versions`.
- **Response:** 200 `ApiResponse<List<TemplateVersionDto>>` theo Version giảm dần.
- **Errors:** 403 thiếu permission; 404 nếu parent không phải system template.
- **Database behavior theo thứ tự:** EXISTS NotificationTemplates theo Id, Scope=System, EventId null. Nếu có, SELECT projection NotificationTemplateVersions theo TemplateId ORDER BY Version DESC. Không có DML.

SQL tương đương minh họa EF:

```sql
SELECT EXISTS (SELECT 1 FROM "NotificationTemplates"
 WHERE "Id" = :id AND "Scope" = :system_scope AND "EventId" IS NULL);
SELECT "Id", "TemplateId", "Version", "PushTitle", "PushContent", "PushImageUrl",
       "EmailSubject", "EmailHtmlContent", "EmailInlineImageUrl", "SmsTextContent",
       "Variables", "Language"
FROM "NotificationTemplateVersions"
WHERE "TemplateId" = :id ORDER BY "Version" DESC;
```
