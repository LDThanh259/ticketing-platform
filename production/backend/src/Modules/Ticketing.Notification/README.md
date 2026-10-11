# Ticketing.Notification

Module thông báo đa kênh: Email, SMS (Telegram), Push (Firebase FCM), real-time (SignalR) và thông báo lên lịch (scheduled).

## Kiến trúc

```
Api/Controllers/    Notifications, NotificationQuery, Templates, DeviceTokens, Preferences, SignalRInternal
Api/Hubs/           NotificationHub (SignalR tại /hubs/notifications)
Api/Services/       SignalRNotificationService
Api/DTOs/           Request/response DTOs
Application/        INotificationService, TemplateService, TemplateRenderingService,
                    UserPreferenceService + interfaces kênh (IEmailService, ISmsService, IPushNotificationService, ISignalRNotificationService)
Domain/Entities/    NotificationEntity, NotificationContent, NotificationAttachment, NotificationLog,
                    NotificationTemplate (+Version), ScheduledNotification, UserDeviceToken, UserNotificationPreference
Infrastructure/     Email/ (EmailService), Sms/ (SmsService qua Telegram), PushNotification/ (FcmService),
                    Persistence/NotificationDbContext (+seeder), 
Workers/            NotificationInitializer, GenericNotificationWorker, ScheduledNotificationWorker
```

## Luồng gửi thông báo

1. Caller tạo thông báo qua `POST /api/notifications` (hoặc qua `INotificationService` từ module khác / `GenericNotificationRequest` trên RabbitMQ).
2. `NotificationService` render nội dung theo template (code) + data.
3. Dựa vào template config kênh (`IsPushEnabled`, `IsEmailEnabled`, `IsSmsEnabled`) và preference của user, gửi qua từng channel:
   - Push → `FcmService` (Firebase Cloud Messaging, dùng device tokens).
   - Email → `EmailService`.
   - SMS → `SmsService` (hiện hạ tầng Telegram).
   - Real-time → `SignalRNotificationService` → hub `NotificationHub` (`/hubs/notifications`).
4. Kết quả ghi vào `NotificationEntity` (status: Pending/Sent/Failed) + `NotificationLog`.

### Email vé sau thanh toán

Ticketing ghi outbox `ticket.issued` cùng transaction phát hành vé. Consumer booking chỉ nhận
sự kiện này, đọc chi tiết qua các contract và lấy token tạm thời từ `ITicketDeliveryReader`;
token được ký bởi `TicketQrSigner` hiện có. Email một lần cho mỗi order, dùng dedup key theo
order và log Email thành công để bỏ qua lần retry sau. Luồng giao vé luôn gửi Email, không
phụ thuộc `EnableEmail` của user hay `IsEmailEnabled` của template. Template `booking.succeeded`
hỗ trợ `{{TicketListHtml}}`; dữ liệu text được HTML-encode. Token và bytes QR không nằm trong
outbox, notification data/content, log hay database.

Email body chỉ tham chiếu tên file PNG đính kèm; mỗi QR chỉ được mã hóa một lần trong request
Brevo. Template riêng của event có thể dùng `{{EventBannerUrl}}` để hiển thị URL thumbnail
công khai ổn định, không nhúng bytes banner vào HTML.

## Endpoints

Tất cả `[Authorize]` — user lấy từ claims (`ICurrentUserContext`).

### Notifications (core)
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/notifications` | Tạo + gửi ngay (templateCode, data, type, attachments...) |
| POST | `/api/notifications/preview` | Render trước nội dung template |
| POST | `/api/notifications/schedule` | Lên lịch gửi (`ScheduledAt`) |
| DELETE | `/api/notifications/schedule/{scheduleId}` | Huỷ lịch |
| GET | `/api/notifications?isRead&page&pageSize` | Danh sách thông báo của user |
| PUT | `/api/notifications/{notificationId}/read` | Đánh dấu đã đọc |
| GET | `/api/notifications/stats` | Thống kê (total/unread/sent/failed, by type/status) |

### NotificationQuery (query trực tiếp DB)
| Method | Route | Mô tả |
|---|---|---|
| GET | `/api/notifications/query?search&isRead&type&page&pageSize` | Tìm kiếm + lọc (ILike trên title/content) |
| GET | `/api/notifications/query/unread-count` | Số chưa đọc |

### Templates (admin)
| Method | Route | Mô tả |
|---|---|---|
| GET | `/api/notification-templates` | Danh sách template |
| GET | `/api/notification-templates/{id}` | Chi tiết kèm versions |
| GET | `/api/notification-templates/by-code/{code}` | Chi tiết theo code |
| POST | `/api/notification-templates` | Tạo template (code duy nhất) |
| PUT | `/api/notification-templates/{id}` | Cập nhật cấu hình kênh |
| GET | `/api/notification-templates/{id}/versions` | Danh sách versions |
| GET | `/api/notification-templates/{id}/versions/{versionId}` | Chi tiết version |
| POST | `/api/notification-templates/{id}/versions` | Thêm version (auto-increment) |

### Device tokens (FCM)
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/device-tokens` | Đăng ký / kích hoạt lại token |
| DELETE | `/api/device-tokens/{id}` | Vô hiệu hoá thiết bị theo ID (chỉ của user hiện tại) |
| GET | `/api/device-tokens` | Danh sách token active |

### Preferences
| Method | Route | Mô tả |
|---|---|---|
| GET | `/api/preferences` | Preference theo từng `NotificationType` |
| PUT | `/api/preferences` | Cập nhật EnableApp/EnableWeb/EnableEmail |

### Internal (backend-to-backend)
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/internal/signalr/send` | Gửi SignalR notification tới 1 user (không hiện trong Swagger do filter `/internal`) |

## SignalR

- Hub: `/hubs/notifications` (`NotificationHub`).
- Client nhận sự kiện khi user nhận thông báo real-time.
- `SignalRInternalController` cho phép module khác (hoặc worker) đẩy thông báo real-time qua HTTP nội bộ.

## Workers

| Worker | Chức năng |
|---|---|
| `NotificationInitializer` | Seed template mặc định (nếu chưa có) |
| `GenericNotificationWorker` | Tiêu thụ message `GenericNotificationRequest` (RabbitMQ) → gửi thông báo |
| `ScheduledNotificationWorker` | Quét `ScheduledNotification` đến hạn → gửi (chỉ khi có Postgres) |

## Cấu hình

```json
"Notification": {
  "Email": { "...": "SMTP config" },
  "Telegram": { "...": "SMS fallback qua Telegram" },
  "Firebase": { "...": "FCM credentials" }
}
```

Khi thiếu cấu hình channel, channel đó trả về no-op (an toàn khi dev local).

## Lưu trữ

- Có Postgres → `NotificationDbContext` + `ScheduledNotificationWorker`.
- Không có → InMemory (dev/test; scheduled worker không chạy).
