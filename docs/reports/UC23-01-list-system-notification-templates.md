# UC23-01 — Xem danh sách template hệ thống

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates đọc danh sách template scope System. Query lọc EventId null, sort theo Code và chỉ project các trường tóm tắt, không load versions. Endpoint read-only trên NotificationTemplates.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-01 |
| Tên | Xem danh sách template hệ thống |
| Mô tả | Liệt kê template thuộc scope System theo Code. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên yêu cầu danh sách system template. |
| Preconditions | Đã xác thực và có permission SystemTemplates. |
| Postconditions | Trả danh sách template dạng tóm tắt; database không đổi. |
| Basic flow | 1. Query scope=System và EventId=null. 2. Sort theo Code. 3. Project DTO tóm tắt và trả danh sách. |
| Alternative flow | Danh sách rỗng nếu chưa có template hệ thống. |
| Exception flow | 403 nếu thiếu permission; lỗi truy vấn được xử lý bởi API middleware. |
| Business rules | Không trả template event-default/event-specific; response không kèm versions. |
| Non-functional requirements | AsNoTracking và projection chỉ các trường cần cho danh sách. |

## Sequence diagram

![SEQ-UC23-01 — Xem danh sách template hệ thống](../diagrams/sequence/by-usecase/seq-UC23-01.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-01.drawio)

## Bảng dữ liệu liên quan

### `NotificationTemplates`

Query dùng `AsNoTracking` và projection. Cột đọc gồm `Scope`, `EventId` để lọc; `Id`, `Code` để định danh/sắp xếp; `Name`, `CurrentVersion`, `IsActive`, `IsPushEnabled`, `IsEmailEnabled`, `IsSmsEnabled` để trả DTO. Không load entity đầy đủ, không đọc bảng versions.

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

## Mapping hành động người dùng và database

### 1. Xem danh sách template hệ thống

- **Handler:** `TemplatesController.GetAll`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `GET /api/notification-templates`.
- **Response:** 200 `ApiResponse<List<TemplateDto>>`; mỗi DTO có Id, Code, Name, CurrentVersion, IsActive và ba cờ kênh.
- **Errors:** 403 nếu thiếu permission.
- **Database behavior theo thứ tự:** SELECT scope=System, `EventId IS NULL`; ORDER BY Code; chỉ projection DTO. Không có DML và không có application-level DML để rollback.

SQL tương đương minh họa EF:

```sql
SELECT "Id", "Code", "Name", "CurrentVersion", "IsActive",
       "IsPushEnabled", "IsEmailEnabled", "IsSmsEnabled"
FROM "NotificationTemplates"
WHERE "Scope" = :system_scope AND "EventId" IS NULL
ORDER BY "Code";
```
