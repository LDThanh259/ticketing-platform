# UC23-08 — Tạo phiên bản nội dung template mới

## Tóm tắt chức năng

Quản trị viên có permission SystemTemplates thêm snapshot nội dung mới cho một system template. Trên relational provider, API mở transaction, khóa row parent bằng SELECT FOR UPDATE, tính max version, insert version rồi cập nhật CurrentVersion trước khi commit. Unique index trên TemplateId/Version bảo vệ tính duy nhất.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC23-08 |
| Tên | Tạo phiên bản nội dung template mới |
| Mô tả | Tạo version kế tiếp với nội dung push/email/SMS, biến và ngôn ngữ. |
| Actors | Quản trị viên / vận hành có NotificationPermissions.SystemTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Quản trị viên gửi nội dung version mới. |
| Preconditions | Đã xác thực; có permission; system template tồn tại. |
| Postconditions | Version mới được thêm và CurrentVersion đồng bộ với số version đó. |
| Basic flow | 1. Xác minh parent System template. 2. Trên relational DB bắt đầu transaction và khóa parent row. 3. Đọc max Version, tạo max+1, insert version. 4. Cập nhật CurrentVersion trong cùng transaction và commit. 5. Trả CreatedAtAction. |
| Alternative flow | Provider non-relational không có transaction/row lock nhánh relational; uniqueness vẫn do cấu hình index/provider. |
| Exception flow | 403 thiếu permission; 404 template không tồn tại/khác scope; lỗi insert/update làm transaction relational rollback. |
| Business rules | Concurrent request cùng template được serialize bằng row lock; template khác không bị khóa; UNIQUE(TemplateId, Version). |
| Non-functional requirements | Transaction bao insert version và update CurrentVersion; không dùng lock table-wide. |

## Sequence diagram

![SEQ-UC23-08 — Tạo phiên bản nội dung template mới](../diagrams/sequence/by-usecase/seq-UC23-08.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC23-08.drawio)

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

### `NotificationTemplateVersions`

Đọc max `Version` của template; insert version mới. FK cascade tới template; unique (`TemplateId`, `Version`).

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

### 1. Tạo phiên bản nội dung template mới

- **Handler:** `TemplatesController.AddVersion`.
- **Access:** permission `NotificationPermissions.SystemTemplates`.
- **Request:** `POST /api/notification-templates/{id:guid}/versions` với trường nội dung PushTitle, PushContent, PushImageUrl, EmailSubject, EmailHtmlContent, EmailInlineImageUrl, SmsTextContent, Variables, Language; trường nullable được default rỗng, Language mặc định vi.
- **Response:** 201 CreatedAtAction tới GetVersion, payload `ApiResponse<TemplateVersionDto>`.
- **Errors:** 403 thiếu permission; 404 nếu template không thuộc System scope hoặc không tồn tại; lỗi DB khác qua xử lý lỗi chung.
- **Database behavior theo thứ tự:** EXISTS parent theo Id/Scope/EventId. Với relational provider, BEGIN; SELECT parent Id FOR UPDATE; SELECT MAX(Version); INSERT version max+1; UPDATE parent CurrentVersion; COMMIT. Lỗi giữa các bước dispose transaction và rollback; non-relational provider không mở explicit transaction/row lock.

SQL minh họa cho nhánh PostgreSQL:

```sql
BEGIN;
SELECT "Id" FROM "NotificationTemplates" WHERE "Id" = :id FOR UPDATE;
SELECT COALESCE(MAX("Version"), 0) FROM "NotificationTemplateVersions"
WHERE "TemplateId" = :id;
INSERT INTO "NotificationTemplateVersions"
  ("Id", "TemplateId", "Version", "PushTitle", "PushContent", "PushImageUrl",
   "EmailSubject", "EmailHtmlContent", "EmailInlineImageUrl", "SmsTextContent",
   "Variables", "Language", "CreatedAt")
VALUES
  (:version_id, :id, :next_version, :push_title, :push_content, :push_image,
   :email_subject, :email_html, :email_image, :sms_content, :variables, :language, :now);
UPDATE "NotificationTemplates" SET "CurrentVersion" = :next_version WHERE "Id" = :id;
COMMIT;
```
