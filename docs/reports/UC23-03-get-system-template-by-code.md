# UC23-03 — Tra cứu template theo mã

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates tra system template bằng Code và nhận toàn bộ version. Bộ lọc yêu cầu Scope=System và EventId null nên không trả template có cùng mã ở scope khác. Thao tác chỉ đọc.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-03 |
| Tên | Tra cứu template theo mã |
| Mô tả | Tra cứu chi tiết system template bằng notification key. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên tra template theo Code. |
| Preconditions | Đã xác thực và có permission SystemTemplates. |
| Postconditions | Trả template cùng versions hoặc 404; database không đổi. |
| Basic flow | 1. Tìm Code trong System scope với EventId null. 2. Include versions. 3. Map chi tiết và trả. |
| Alternative flow | Không có. |
| Exception flow | 403 thiếu permission; 404 khi không có template phù hợp. |
| Business rules | Code được so khớp đúng bằng giá trị query; giới hạn system scope. |
| Non-functional requirements | AsNoTracking; read-only. |

## Sequence diagram

![SEQ-UC23-03 — Tra cứu template theo mã](../diagrams/sequence/by-usecase/seq-UC23-03.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-03.drawio)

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

Query materialize entity đầy đủ và `Include` toàn bộ versions.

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

### 1. Tra cứu template theo mã

- **Handler:** `TemplatesController.GetByCode`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `GET /api/notification-templates/by-code/{code}`.
- **Response:** 200 `ApiResponse<TemplateDetailDto>`; 404 nếu không có template thuộc System scope.
- **Errors:** 403 thiếu permission; 404 không tìm thấy.
- **Database behavior theo thứ tự:** SELECT template theo Code, Scope=System, EventId null, Include versions; map response trong ứng dụng. Không có DML.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "NotificationTemplates"
WHERE "Code" = :code AND "Scope" = :system_scope AND "EventId" IS NULL
LIMIT 1;
SELECT * FROM "NotificationTemplateVersions"
WHERE "TemplateId" = :template_id;
```
