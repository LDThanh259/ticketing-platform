# UC24-01 — Tạo và gửi thông báo thủ công cho chính mình

## Tóm tắt chức năng

Người dùng đã đăng nhập yêu cầu gửi notification tới chính tài khoản lấy từ claims; body không nhận recipient UserId. Service render template hiện hành hoặc fallback, lưu notification và attachments trước rồi dispatch InApp cùng các kênh được bật. Ghi notification và gửi tới provider không nằm trong một transaction chung; lỗi gửi được log trước khi exception lan lên API.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-01 |
| Tên | Tạo và gửi thông báo thủ công cho chính mình |
| Mô tả | Tạo notification cá nhân theo template code, dữ liệu, loại và tùy chọn payload/attachment. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng gửi yêu cầu tạo notification cho chính mình. |
| Preconditions | Đã xác thực; current-user context xác định UserId. |
| Postconditions | Notification được lưu và dispatch theo cấu hình; attachment được lưu nếu có; trạng thái và logs theo channel được ghi. |
| Basic flow | 1. Lấy recipient từ claims. 2. Resolve template/config và render snapshot hoặc fallback. 3. Insert notification/attachments. 4. Resolve preference và channels. 5. Gửi từng channel, ghi logs/status rồi trả response. |
| Alternative flow | Template không resolve thì dùng fallback; InApp luôn có. Kênh khác phụ thuộc template, preference, token/profile. |
| Exception flow | 401 thiếu UserId; suppression hoặc lỗi delivery có thể ném exception. HTTP mapping của NotificationDeliveryFailedException cần xác nhận ở middleware. |
| Business rules | Không cho client chọn người nhận. ExpiredAt mặc định 72 giờ. FCM token invalid có thể bị deactivate; channel success log có unique guard. |
| Non-functional requirements | Persistence trước delivery; database và provider không có transaction chung. |

## Sequence diagram

![SEQ-UC24-01 — Tạo và gửi thông báo thủ công cho chính mình](../diagrams/sequence/by-usecase/seq-UC24-01.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-01.drawio)

## Bảng dữ liệu liên quan

### `Notifications`
PK `Id`; nullable `TemplateId` FK → `NotificationTemplates.Id` ON DELETE RESTRICT. Indexes: `UserId`, `Status`, (`UserId`, `IsRead`), `CreatedAt`, `ExpiredAt`. `Content` là owned JSON; `Logs` và `Attachments` có quan hệ 1:n cascade.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID. |
| `UserId` | uuid, NOT NULL | Người nhận; không có FK cấu hình. |
| `TemplateId` | uuid NULL, FK | Template đã chọn. |
| `Content` | jsonb, owned | Snapshot các kênh. |
| `Type` | text, NOT NULL | NotificationType. |
| `Data` | jsonb | Dữ liệu render. |
| `ActionCode` | varchar(100) NULL | Mã hành động. |
| `Payload` | jsonb | Payload. |
| `Status` | text, NOT NULL | Trạng thái gửi. |
| `Priority` | text, NOT NULL | Mức ưu tiên. |
| `ExpiredAt` | timestamptz NULL | Hạn mặc định 72 giờ. |
| `IsRead` | boolean, NOT NULL | Trạng thái đọc. |
| `ReadAt` | timestamptz NULL | Thời điểm đọc. |
| `CreatedAt` | timestamptz, NOT NULL | Tạo lúc. |
| `UpdatedAt` | timestamptz NULL | Cập nhật lúc. |

### `NotificationAttachments` (khi có attachment)
PK `Id`; FK `NotificationId` → `Notifications.Id` ON DELETE CASCADE. Cột khác: `FileName` varchar(255) NOT NULL, `FilePath` varchar(1000) NOT NULL, `ContentType` varchar(100) (non-nullable entity property; max length configured), `FileSize` bigint NOT NULL, `CreatedAt` timestamptz NOT NULL.

### `NotificationLogs`
PK `Id`; FK `NotificationId` → `Notifications.Id` ON DELETE CASCADE. Cột: `Channel` text NOT NULL, `Status` text NOT NULL, `ErrorMessage` varchar(2000) NULL, `RequestPayload`/`ResponsePayload` jsonb NULL, `RetryCount` integer NOT NULL, `CreatedAt` timestamptz NOT NULL. Indexes NotificationId/Status/CreatedAt; partial UNIQUE (NotificationId, Channel) WHERE Status='Success'.

### `UserNotificationPreferences`
Đọc theo UserId/type; nếu thiếu, tạo mặc định. Columns: Id uuid PK; UserId uuid NOT NULL; NotificationType text NOT NULL; EnableApp/EnableWeb/EnableEmail boolean NOT NULL; CustomSettings jsonb; CreatedAt timestamptz NOT NULL; UpdatedAt timestamptz NULL. UNIQUE (UserId, NotificationType); không FK.

### `UserDeviceTokens`
Đọc để chọn/gửi FCM; có thể cập nhật token invalid. Columns: Id uuid PK; UserId uuid NOT NULL; Token varchar(500) NOT NULL UNIQUE; DeviceType text NOT NULL; Platform varchar(50) NOT NULL; AppVersion varchar(50); IsActive boolean NOT NULL; LastUsedAt/CreatedAt timestamptz NOT NULL; UpdatedAt timestamptz NULL. Indexes UserId, (UserId, IsActive), LastUsedAt; không FK.

### `NotificationUsers`
Profile mirror được query theo Id để lấy Email hoặc PhoneNumber. PK `Id` uuid; `Email` varchar(255) NULL; `PhoneNumber` varchar(30) NULL; cả hai có index. `Username` varchar(100) không được query ở luồng này. Không có FK được cấu hình và không ghi trong use case.

## Mapping hành động người dùng và database

### 1. Tạo và gửi thông báo thủ công cho chính mình

- **Handler:** `NotificationsController.CreateNotification` → `NotificationService.CreateNotificationAsync`.
- **Access:** `[Authorize]`; recipient lấy từ `ICurrentUserContext.UserId`.
- **Request:** JSON TemplateCode, Data, Type, ActionCode?, Payload?, Attachments[], Priority. Không có UserId.
- **Response:** 200 `ApiResponse<NotificationResponse>`.
- **Errors:** 401 thiếu UserId; suppression; delivery exception sau khi logs được lưu. HTTP status của delivery exception cần xác nhận trong middleware.
- **Database behavior theo thứ tự:** Resolve template/config và render; insert Notifications cùng NotificationAttachments trong SaveChanges đầu. Khi có template, lấy/khởi tạo preference; đọc device/profile và gọi provider/SignalR. Sau dispatch insert NotificationLogs và update Notifications.Status/UpdatedAt trong SaveChanges tiếp theo. Token invalid có thể bị deactivate. Không có transaction bao DB + provider.

SQL tương đương minh họa EF, giản lược:

```sql
INSERT INTO "Notifications"
 ("Id","UserId","TemplateId","Content","Type","Data","ActionCode","Payload","Status",
  "Priority","ExpiredAt","IsRead","CreatedAt","UpdatedAt")
VALUES (:id,:user_id,:template_id,:content,:type,:data,:action,:payload,'Created',
        :priority,:now + INTERVAL '72 hours',FALSE,:now,:now);
-- Attachments (nếu có) được insert cùng lần SaveChanges đầu.
-- Preference/device/profile queries và provider calls xảy ra trước lần lưu dưới.
INSERT INTO "NotificationLogs"
 ("Id","NotificationId","Channel","Status","ErrorMessage","RequestPayload",
  "ResponsePayload","RetryCount","CreatedAt")
VALUES (:log_id,:id,:channel,:status,:error,:request,:response,0,:now);
UPDATE "Notifications" SET "Status"=:status,"UpdatedAt"=:now WHERE "Id"=:id;
```
