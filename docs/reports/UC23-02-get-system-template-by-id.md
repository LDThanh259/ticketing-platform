# UC23-02 — Xem template theo định danh

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates đọc template hệ thống theo ID, kèm toàn bộ versions và nội dung. Query chỉ chấp nhận Scope=System cùng EventId null. Không tìm thấy template phù hợp thì trả 404; thao tác không ghi dữ liệu.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-02 |
| Tên | Xem template theo định danh |
| Mô tả | Đọc chi tiết system template và lịch sử version theo ID. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên yêu cầu một template cụ thể. |
| Preconditions | Đã xác thực; có permission SystemTemplates; ID hợp lệ. |
| Postconditions | Trả chi tiết template cùng versions; database không đổi. |
| Basic flow | 1. Tìm template theo Id, Scope=System, EventId=null và Include Versions. 2. Map template cùng versions sang DTO. 3. Trả response. |
| Alternative flow | Không có. |
| Exception flow | 403 nếu thiếu permission; 404 nếu ID không phải system template hoặc không tồn tại. |
| Business rules | Không expose event-scoped templates qua API admin hệ thống. |
| Non-functional requirements | AsNoTracking; đọc snapshot template/version nhất quán theo query EF. |

## Sequence diagram

![SEQ-UC23-02 — Xem template theo định danh](../diagrams/sequence/by-usecase/seq-UC23-02.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-02.drawio)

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

`FirstOrDefaultAsync` materialize entity đầy đủ và `Include` collection versions, nên toàn bộ cột mapped của cả hai bảng được đọc.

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

### 1. Xem template theo định danh

- **Handler:** `TemplatesController.GetById`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `GET /api/notification-templates/{id:guid}`.
- **Response:** 200 `ApiResponse<TemplateDetailDto>` gồm thông tin template và list versions; 404 nếu không tìm thấy scope phù hợp.
- **Errors:** 403 thiếu permission; 404 ID không có hoặc không thuộc System scope.
- **Database behavior theo thứ tự:** SELECT template theo Id, Scope=System, EventId null, Include versions. MapToDetail/MapVersionToDto chạy trong ứng dụng. Không có DML.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "NotificationTemplates"
WHERE "Id" = :id AND "Scope" = :system_scope AND "EventId" IS NULL
LIMIT 1;
SELECT * FROM "NotificationTemplateVersions"
WHERE "TemplateId" = :id;
```
