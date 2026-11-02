# UC23-04 — Tạo template thông báo hệ thống

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates tạo row NotificationTemplate ở scope System. API kiểm tra trùng Code trong đúng scope, sau đó tạo template active với CurrentVersion=1 và cập nhật ba cờ kênh từ request. API hiện không thêm row NotificationTemplateVersion trong luồng tạo.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-04 |
| Tên | Tạo template thông báo hệ thống |
| Mô tả | Tạo metadata system template mới và cấu hình kênh. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên gửi thông tin template mới. |
| Preconditions | Đã xác thực; có permission; Code và Name được cung cấp. |
| Postconditions | Metadata template được insert; CurrentVersion khởi tạo 1; chưa có version content được tạo bởi endpoint này. |
| Basic flow | 1. Kiểm tra Code + System scope + EventId null. 2. Nếu trùng trả Conflict. 3. Khởi tạo template và kênh. 4. Insert, trả CreatedAtAction. |
| Alternative flow | Không có. |
| Exception flow | 403 thiếu permission; 409 Code đã tồn tại trong scope System; lỗi DB nếu SaveChanges thất bại. |
| Business rules | Chỉ trùng Code trong cùng scope System bị từ chối; partial unique index vẫn bảo vệ khi có concurrent request. Version content không được tạo tại API này. |
| Non-functional requirements | Kiểm tra trùng trước insert nhưng database unique index là ràng buộc cuối; không có explicit transaction ngoài SaveChanges. |

## Sequence diagram

![SEQ-UC23-04 — Tạo template thông báo hệ thống](../diagrams/sequence/by-usecase/seq-UC23-04.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-04.drawio)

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

Endpoint kiểm tra `Code`/`Scope`/`EventId` rồi insert toàn bộ cột template. Không ghi `NotificationTemplateVersions`.

## Mapping hành động người dùng và database

### 1. Tạo template thông báo hệ thống

- **Handler:** `TemplatesController.Create`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** JSON `Code`, `Name`, `IsPushEnabled`, `IsEmailEnabled`, `IsSmsEnabled`.
- **Response:** 201 CreatedAtAction tới GetById, payload `ApiResponse<TemplateDto>`.
- **Errors:** 403 thiếu permission; 409 nếu đã có Code trong System scope.
- **Database behavior theo thứ tự:** SELECT EXISTS theo Code, Scope=System, EventId null. Nếu có thì Conflict, không ghi. Nếu không, domain tạo row với CurrentVersion=1, IsActive=true, mặc định channels rồi áp dụng ba cờ request; INSERT NotificationTemplates và SaveChanges. Không insert version content; không có explicit transaction bên ngoài SaveChanges.

SQL tương đương minh họa EF:

```sql
SELECT EXISTS (
  SELECT 1 FROM "NotificationTemplates"
  WHERE "Code" = :code AND "Scope" = :system_scope AND "EventId" IS NULL
);
INSERT INTO "NotificationTemplates"
  ("Id", "Code", "Name", "Scope", "EventId", "CurrentVersion", "IsActive",
   "IsPushEnabled", "IsEmailEnabled", "IsSmsEnabled", "CreatedAt", "UpdatedAt")
VALUES
  (:id, :code, :name, :system_scope, NULL, 1, TRUE,
   :push_enabled, :email_enabled, :sms_enabled, :now, :now);
```
