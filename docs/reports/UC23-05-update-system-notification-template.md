# UC23-05 — Cập nhật thông tin / kênh của template

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates cập nhật các cờ kênh của system template. Handler load entity theo ID và System scope, sau đó chỉ đổi IsPushEnabled, IsEmailEnabled, IsSmsEnabled và UpdatedAt. Request/handler hiện không cập nhật Name hoặc Code dù title catalog ghi cập nhật thông tin.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-05 |
| Tên | Cập nhật thông tin / kênh của template |
| Mô tả | Cập nhật cấu hình channel của system template theo ID. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên lưu channel config. |
| Preconditions | Đã xác thực, có permission và template thuộc System scope tồn tại. |
| Postconditions | Các cờ kênh được cập nhật; Code/Name/versions giữ nguyên. |
| Basic flow | 1. Load template theo ID và scope. 2. Nếu không có trả 404. 3. Cập nhật ba cờ kênh và UpdatedAt. 4. SaveChanges, trả true. |
| Alternative flow | Không có. |
| Exception flow | 403 thiếu permission; 404 nếu không có system template. |
| Business rules | Request chỉ có ba boolean kênh; không đổi Name, Code, IsActive hoặc version content. |
| Non-functional requirements | Một lần SaveChanges; không tạo version mới. |

## Sequence diagram

![SEQ-UC23-05 — Cập nhật thông tin / kênh của template](../diagrams/sequence/by-usecase/seq-UC23-05.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-05.drawio)

## Bảng dữ liệu liên quan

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

Handler load entity đầy đủ. Cột ghi: `IsPushEnabled`, `IsEmailEnabled`, `IsSmsEnabled`, `UpdatedAt`.

## Mapping hành động người dùng và database

### 1. Cập nhật thông tin / kênh của template

- **Handler:** `TemplatesController.Update`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `PUT /api/notification-templates/{id:guid}` với `IsPushEnabled`, `IsEmailEnabled`, `IsSmsEnabled`.
- **Response:** 200 `ApiResponse<bool>` với true.
- **Errors:** 403 thiếu permission; 404 ID không có hoặc không thuộc System scope.
- **Database behavior theo thứ tự:** SELECT entity đầy đủ WHERE Id=:id AND Scope=System AND EventId IS NULL. Domain cập nhật ba cờ và UpdatedAt=UTC now; SaveChanges ghi các cột đó. Không update Code/Name và không tạo NotificationTemplateVersion.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "NotificationTemplates"
WHERE "Id" = :id AND "Scope" = :system_scope AND "EventId" IS NULL
LIMIT 1;
UPDATE "NotificationTemplates"
SET "IsPushEnabled" = :push_enabled,
    "IsEmailEnabled" = :email_enabled,
    "IsSmsEnabled" = :sms_enabled,
    "UpdatedAt" = :now
WHERE "Id" = :id;
```
