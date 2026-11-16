# Notification — User delivery and preferences

## Chức năng

1. Gửi/tạo notification, preview và schedule (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:40-130`).
2. Hộp thư, đánh dấu đã đọc, thống kê và query read model (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:135-212`; `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:29-110`).
3. Quản lý FCM device tokens (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:32-130`).
4. User notification preferences (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:34-82`).

Các endpoint `/api/notifications` quản lý hộp thư của user hiện tại; API lấy `UserId` từ claims, không để body chọn người nhận. Request gửi notification chọn template code, biến render, loại, action, payload, attachment và ưu tiên; service dựng nội dung, lưu notification rồi các channel worker thực hiện gửi. Preview chỉ render để hiển thị, còn schedule lưu thời điểm gửi tương lai. Device token và preferences cũng được giới hạn theo actor hiện tại (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:12-34,40-63,68-83,135-165`; `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:32-130`; `production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:34-82`).

## Endpoints

| Method / path | Handler; request → response | Quyền, lỗi và ghi |
|---|---|---|
| POST `/api/notifications` | `Create`; body `{templateCode,data,type,actionCode?,payload?,attachments?,priority?}`; `data` supplies template variables; response `NotificationResponse` shows created notification/content and delivery status (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:40-63`; DTO `production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:8-16,33-46`). | User ID comes from authenticated claims; 401 without user. Service validates template/content and creates the notification for that user; DB records message and delivery work/log rows. External channel send occurs asynchronously. |
| POST `/api/notifications/preview` | `Preview`; body identifies `templateCode` and `data` variables; returns rendered preview without creating a durable notification (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:68-74`; DTO `production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:8-20`). | Template render/unknown variable errors returned by service. It does not send to FCM/email/SMS or write notification history. |
| POST `/api/notifications/schedule` | `Schedule`; notification fields plus `scheduledAt` (and scheduling settings) → scheduled item ID/status/time (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:79-104`; request DTO `production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:22-30`). | Requires current user. Validates template and scheduled time, INSERTs scheduled notification; worker later creates/delivers it. Cancel is allowed only while pending. |
| DELETE `/api/notifications/schedule/{scheduleId}` | `CancelSchedule`; ID → result (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:106-130`). | Authenticated; 404 missing schedule, 409 if no longer pending; marks/cancels through service. |
| GET `/api/notifications` | `GetUserNotifications`; optional `isRead`, `page`, `pageSize`; returns the actor's page of notification response rows plus paging metadata (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:135-165`). | Authenticated; actor-scoped query. Invalid/out-of-range paging is normalized by `PageRequest`; read-only. |
| PUT `/api/notifications/{notificationId}/read` | `MarkAsRead`; notification ID on path, no body; response confirms successful mark-read (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:172-190`). | Authenticated; only updates a row belonging to current user; foreign/missing notification is not exposed as another user's data. UPDATE `IsRead` and read timestamp. |
| GET `/api/notifications/stats` | `GetStats`; no body → notification stats (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:195-212`). | Authenticated, actor-scoped read. |
| GET `/api/notifications/query` | `NotificationQueryController.GetNotifications`; query `search,isRead,type,page,pageSize` → paged projection (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:29-91`). | `[Authorize]`; 401 if no UserId; direct DB query, `ILIKE` on push title/content. |
| GET `/api/notifications/query/unread-count` | `GetUnreadCount`; → integer (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:94-110`). | Authenticated; actor-scoped count. |
| POST `/api/device-tokens` | `RegisterToken`; body `{token,deviceType,platform,appVersion?}`; response confirms registration/activation (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:32-77`; DTO `production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:49-54`). | Authenticated; owner is current actor. Service upserts by unique token: existing row is associated/reactivated for this user; new token INSERTs row. |
| DELETE `/api/device-tokens/{id}` | `DeactivateToken`; token ID (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:79-107`). | Authenticated; only actor's token; deactivates. |
| GET `/api/device-tokens` | `ListTokens`; token list (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:112-130`). | Authenticated; actor-scoped read. |
| GET `/api/preferences` | `GetPreferences`; current user preferences (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:34`). | Authenticated; read-only. |
| PUT `/api/preferences` | `UpdatePreferences`; body `{notificationType,enableApp?,enableWeb?,enableEmail?}`; response success envelope (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:63-82`; DTO `production/backend/src/Modules/Ticketing.Notification/Api/DTOs/CreateNotificationRequest.cs:57-62`). | Authenticated; upserts the current user's row for that notification type. Omitted/null channel value leaves the existing channel choice unchanged; new preferences INSERT a row. |

## Luồng và schema

Controller xác thực current user, chuyển DTO sang service và map entity sang DTO. INotificationService resolve template/render content theo kênh, lưu trạng thái; worker đọc công việc pending rồi gọi FCM/email/SMS. Query route là SELECT projection AsNoTracking và ILIKE search (NotificationsController.cs:40-63,135-212; NotificationQueryController.cs:46-91). NotificationDbContext khai báo DbSets; cấu trúc quan hệ nằm trong configurations và model snapshot (NotificationDbContext.cs:15-37).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **Notifications** | Id, UserId UUID; TemplateId UUID?; `Content` jsonb chứa PushTitle varchar(500), PushContent varchar(2000), PushImageUrl varchar(1000), EmailSubject varchar(500), EmailBody varchar(10000), EmailImageUrl varchar(1000), SmsContent varchar(500); Type/Status/Priority enum lưu string; Data/Payload jsonb; ActionCode varchar(100)?; IsRead bool; ExpiredAt/ReadAt/UpdatedAt timestamptz?; CreatedAt timestamptz | PK Id; FK TemplateId RESTRICT; indexes UserId, Status, (UserId,IsRead), CreatedAt, ExpiredAt. Logs/attachments cascade. Nội dung từng kênh là các key trong cột JSONB `Content`, không phải bảy cột SQL riêng (NotificationConfiguration.cs:12-49; NotificationEntity.cs:8-23; NotificationContent.cs:7-17). |
| **NotificationLogs** | Id, NotificationId UUID; Channel/Status enum strings; Error text varchar(2000)?; Request/Response jsonb?; RetryCount integer; CreatedAt timestamptz | PK Id; FK NotificationId; unique (NotificationId,Channel) filtered Success; indexes notification/status/created (NotificationLogConfiguration.cs:10-31; NotificationLog.cs:8-20). |
| **UserDeviceTokens** | Id, UserId UUID; Token varchar(500); DeviceType enum string; Platform/AppVersion varchar(50); IsActive bool; CreatedAt/UpdatedAt/LastUsedAt timestamps | PK Id; Token unique; indexes UserId, (UserId,IsActive), LastUsedAt; no Identity FK in this context (UserDeviceTokenConfiguration.cs:10-29). |
| **UserNotificationPreferences** | Id, UserId UUID; NotificationType enum string; EnableApp, EnableWeb, EnableEmail bool; CustomSettings jsonb; CreatedAt timestamptz; UpdatedAt timestamptz? | PK Id; unique (UserId,NotificationType); không có FK tới Identity user (UserNotificationPreferenceConfiguration.cs:10-34; UserNotificationPreference.cs:8-16). |
| **ScheduledNotifications** | Id, UserId, TemplateId UUID; `Content` jsonb với PushTitle/PushContent/PushImageUrl, EmailSubject/EmailBody/EmailImageUrl, SmsContent; Data jsonb; Type/Status enum string; ScheduledAt timestamptz; Timezone varchar(50) default UTC; MaxRetries integer default 3; RetryConfig text; SentAt/CancelledAt/UpdatedAt timestamptz?; CreatedAt timestamptz | PK Id; indexes UserId, (ScheduledAt,Status), Status; mapping không khai báo FK UserId/TemplateId (ScheduledNotificationConfiguration.cs:14-54). |
| **NotificationAttachments** | Id, NotificationId UUID; FileName varchar(255); FilePath varchar(1000); ContentType varchar(100)?; FileSize bigint; CreatedAt timestamptz | PK Id; FK NotificationId CASCADE (NotificationAttachmentConfiguration.cs:10-21; NotificationAttachment.cs:7-15). |

Quan hệ chính: Notifications 1—n NotificationLogs/Attachments; template reference được giữ RESTRICT; user IDs và scheduled TemplateId không có FK Identity/template theo mapping đang kiểm tra. Kiểu/độ dài nêu trong bảng được lấy từ configuration/snapshot.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    NOTIFICATIONS ||--o{ NOTIFICATION_LOGS : notification_id
    NOTIFICATIONS ||--o{ NOTIFICATION_ATTACHMENTS : notification_id
    NOTIFICATION_TEMPLATES o|--o{ NOTIFICATIONS : template_id_restrict
    NOTIFICATIONS {
        uuid id PK
        uuid user_id
        uuid template_id FK
        jsonb content
        string status
        bool is_read
        jsonb data
        timestamptz created_at
    }
    NOTIFICATION_LOGS {
        uuid id PK
        uuid notification_id FK
        string channel
        string status
        int retry_count
    }
    NOTIFICATION_ATTACHMENTS {
        uuid id PK
        uuid notification_id FK
        string file_path
        bigint file_size
    }
    USER_DEVICE_TOKENS {
        uuid id PK
        uuid user_id
        string token UK
        bool is_active
    }
    USER_NOTIFICATION_PREFERENCES {
        uuid id PK
        uuid user_id
        string notification_type
        jsonb custom_settings
    }
    SCHEDULED_NOTIFICATIONS {
        uuid id PK
        uuid user_id
        uuid template_id
        jsonb content
        jsonb data
        timestamptz scheduled_at
        string status
    }
```

Các FK vật lý là notification→logs/attachments và notification→template (RESTRICT). UserId và ScheduledNotifications.TemplateId không có FK Identity/template theo mapping Notification đang kiểm tra; device, preference, schedule là bảng độc lập. Cột đầy đủ và giới hạn chuỗi nằm ở bảng schema phía trên.

### Diễn biến schema qua migrations

Migrations nằm trong production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có schema Notification. **Sau:** tạo notification, logs, devices, preferences, schedules, attachments, template/version tables và quan hệ/index cơ bản (20260815154109_Initial.cs:14-320). |
| Template scope | **Trước:** template chưa phân biệt template toàn hệ thống với template riêng event. **Sau:** thêm EventId/Scope vào NotificationTemplates; thay unique/index theo Code bằng filtered unique riêng cho system/event và index scope/event (20261004104706_AddNotificationTemplateScopes.cs:18-47). |

### Thay đổi dữ liệu từ API

| Luồng | Bảng/cột ghi | Nguồn giá trị/điều kiện |
|---|---|---|
| Gửi notification | INSERT Notifications và delivery/log rows theo channel | User/content/type/template/data từ request/service render; status/retry/time do service đặt; worker cập nhật send status và provider response (NotificationsController.cs:40-63,135-212; NotificationLog.cs:23-46). |
| Schedule/cancel | INSERT ScheduledNotifications; cancel đổi status/time hoặc xóa pending row theo service path | ScheduleAt/Timezone/content/template từ request; chỉ pending schedule được cancel; exact SQL branch phụ thuộc service. |
| Mark read | UPDATE IsRead, ReadAt, UpdatedAt | Actor hiện tại và server time; chỉ notification thuộc user được phép cập nhật. |
| Register/deactivate device | INSERT/reactivate token hoặc UPDATE IsActive/UpdatedAt/LastUsedAt | Token/platform/device fields từ request; unique Token ngăn duplicate; timestamps do entity/service (UserDeviceToken.cs:44-60). |
| Preferences | UPSERT channel booleans/CustomSettings/UpdatedAt theo (UserId,NotificationType) | Request values; unique pair xác định row (UserNotificationPreference.cs:40-58). |
| Read/query | SELECT | Không sửa DB; background delivery worker mới phát external notifications. |

External effects: gửi push/email/SMS/in-app qua provider; DB rollback không thể thu hồi provider send đã thành công. Object attachments/storage provider cũng không được chứng minh atomic cùng notification transaction. Exact transaction boundary cho từng method nằm trong service/worker; controller không chứng minh atomic commit cho toàn bộ channel sends.

## Chưa rõ

Create/schedule authorization and precise body DTO properties vary by action/service; actual provider success, retry and DLQ behavior are runtime-dependent. Query controller bypasses a search/read model per its comment and queries the notification DB directly (`production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:10-12`).


