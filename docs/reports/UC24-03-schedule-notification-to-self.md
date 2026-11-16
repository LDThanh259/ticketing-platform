# UC24-03 — Lên lịch gửi thông báo cho chính mình

## Tóm tắt chức năng

Người dùng đã đăng nhập đặt lịch notification cho UserId lấy từ claims. Service yêu cầu ScheduledAt ở tương lai, render template ngay lúc tạo và lưu snapshot content cùng dữ liệu khôi phục request vào ScheduledNotifications. Endpoint chưa dispatch; worker xử lý lịch đến hạn sau này.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-03 |
| Tên | Lên lịch gửi thông báo cho chính mình |
| Mô tả | Tạo lịch gửi cá nhân với nội dung được render khi đặt lịch. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng gửi yêu cầu đặt lịch notification. |
| Preconditions | Đã xác thực; ScheduledAt lớn hơn UTC now; template active tồn tại. |
| Postconditions | Một ScheduledNotification Pending được lưu, chưa gửi. |
| Basic flow | 1. Lấy UserId hiện tại. 2. Validate thời gian. 3. Lấy template/render snapshot. 4. Lưu lịch timezone UTC, MaxRetries=3; trả ID. |
| Alternative flow | ActionCode, Payload, attachments được lưu trong Data với key nội bộ để worker khôi phục request. |
| Exception flow | 401 thiếu UserId; ScheduledTimeInPast nếu thời gian không ở tương lai; TemplateNotFound nếu template thiếu/inactive. |
| Business rules | Worker dùng snapshot content; lịch mới Pending; UserId không nhận từ body. |
| Non-functional requirements | Một SaveChanges; không gọi provider trong API này. |

## Sequence diagram

![SEQ-UC24-03 — Lên lịch gửi thông báo cho chính mình](../diagrams/sequence/by-usecase/seq-UC24-03.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-03.drawio)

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

### `ScheduledNotifications`
PK `Id`; required UserId/TemplateId nhưng không có FK relation cấu hình. Indexes UserId, (ScheduledAt, Status), Status. Content owned JSON; Data jsonb gồm input và metadata khôi phục.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | Schedule ID. |
| `UserId` | uuid, NOT NULL | Current user. |
| `TemplateId` | uuid, NOT NULL | Template resolve. |
| `Content` | jsonb, owned | Nội dung snapshot. |
| `Data` | jsonb | Data và metadata nội bộ. |
| `Type` | text, NOT NULL | Enum. |
| `ScheduledAt` | timestamptz, NOT NULL | Thời điểm dự kiến. |
| `Timezone` | varchar(50), default UTC | Service gán UTC. |
| `MaxRetries` | integer, default 3 | Retry limit. |
| `RetryConfig` | text | Khởi tạo chuỗi rỗng. |
| `Status` | text, NOT NULL | Khởi tạo Pending. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |
| `UpdatedAt` | timestamptz NULL | Thời điểm cập nhật. |

`RetryCount` bị Ignore trong EF; retry metadata được giữ trong `Data`.

## Mapping hành động người dùng và database

### 1. Lên lịch gửi thông báo cho chính mình

- **Handler:** `NotificationsController.ScheduleNotification` → `NotificationService.ScheduleNotificationAsync`.
- **Access:** `[Authorize]`; UserId từ claims/context.
- **Request:** JSON TemplateCode, Data, Type, ScheduledAt, ActionCode?, Payload?, Attachments[]. Controller không truyền Priority nên service dùng Normal.
- **Response:** 200 `ApiResponse<Guid>` schedule ID.
- **Errors:** 401; ScheduledTimeInPast; TemplateNotFound.
- **Database behavior theo thứ tự:** Validate ScheduledAt; SELECT template/version để render. Clone Data, thêm metadata nội bộ, tạo Pending schedule UTC/3 retries. INSERT ScheduledNotifications và SaveChanges một lần. Không ghi Notifications/Logs hoặc gửi channel ở endpoint.

SQL tương đương minh họa EF:

```sql
SELECT t.*, v.* FROM "NotificationTemplates" t
JOIN "NotificationTemplateVersions" v
 ON v."TemplateId"=t."Id" AND v."Version"=t."CurrentVersion"
WHERE t."Code"=:code AND t."IsActive"=TRUE;
INSERT INTO "ScheduledNotifications"
 ("Id","UserId","TemplateId","Content","Data","Type","ScheduledAt","Timezone",
  "MaxRetries","RetryConfig","Status","CreatedAt","UpdatedAt")
VALUES (:id,:user_id,:template_id,:content,:data,:type,:at,'UTC',3,'','Pending',:now,:now);
```
