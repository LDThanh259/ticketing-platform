# UC23-07 — Xem một phiên bản template

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates đọc một version theo template ID và version ID. Query kiểm tra quan hệ TemplateId, đồng thời yêu cầu parent template có Scope=System và EventId null. Kết quả map một DTO; endpoint read-only.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-07 |
| Tên | Xem một phiên bản template |
| Mô tả | Đọc nội dung chi tiết một version thuộc system template. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên mở một version cụ thể. |
| Preconditions | Đã xác thực và có permission SystemTemplates. |
| Postconditions | Trả version hoặc 404; database không đổi. |
| Basic flow | 1. Tìm version theo TemplateId và version ID. 2. Kiểm tra parent nằm trong System scope. 3. Map DTO và trả. |
| Alternative flow | Không có. |
| Exception flow | 403 thiếu permission; 404 nếu version/parent không tồn tại hoặc parent thuộc scope khác. |
| Business rules | Version phải thuộc template ID trên route. |
| Non-functional requirements | AsNoTracking; không có DML. |

## Sequence diagram

![SEQ-UC23-07 — Xem một phiên bản template](../diagrams/sequence/by-usecase/seq-UC23-07.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-07.drawio)

## Bảng dữ liệu liên quan

### `NotificationTemplates`

Parent subquery chỉ kiểm tra `Id`, `Scope`, `EventId`.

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

EF materialize version đầy đủ trước khi map DTO.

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

### 1. Xem một phiên bản template

- **Handler:** `TemplatesController.GetVersion`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `GET /api/notification-templates/{id:guid}/versions/{versionId:guid}`.
- **Response:** 200 `ApiResponse<TemplateVersionDto>`; 404 khi không có cặp version/template hợp lệ.
- **Errors:** 403 thiếu permission; 404 không tìm thấy.
- **Database behavior theo thứ tự:** SELECT version theo TemplateId và version Id, kèm EXISTS parent template trong System scope/EventId null. Không có DML.

SQL tương đương minh họa EF:

```sql
SELECT v.* FROM "NotificationTemplateVersions" v
WHERE v."TemplateId" = :template_id AND v."Id" = :version_id
  AND EXISTS (SELECT 1 FROM "NotificationTemplates" t
              WHERE t."Id" = :template_id AND t."Scope" = :system_scope
                AND t."EventId" IS NULL)
LIMIT 1;
```
