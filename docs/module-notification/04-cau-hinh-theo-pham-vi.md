# Cấu hình thông báo theo phạm vi + gửi thông báo sự kiện

Bổ sung cho [`01-nghiep-vu.md`](01-nghiep-vu.md) / [`02-ky-thuat.md`](02-ky-thuat.md).
Ba tài liệu cũ ghim theo commit nên không sửa chúng ở đây.

## 1. Hai phạm vi thông báo độc lập

| Phạm vi | Mô tả | Ai cấu hình |
|---|---|---|
| **Thông báo hệ thống** | Thuộc tài khoản/nền tảng, không gắn event (bảo mật tài khoản, vận hành hệ thống). | Chỉ admin |
| **Thông báo sự kiện** | Gắn với event cụ thể (booking, thanh toán…). | Admin cấu hình mặc định; ban tổ chức cấu hình riêng cho event mình quản lý |

Hai nhóm dùng các **notification key riêng** (`NotificationKeyCatalog.Group`):
key hệ thống chỉ cấu hình được ở phạm vi `System`, key sự kiện chỉ ở
`EventDefault`/`EventSpecific`. Cấu hình sự kiện không ghi đè được template hệ thống
và ngược lại.

## 2. Quyền

Ba mã **riêng cho module Notification** — không dùng quyền Catalog/Users/Audit hay quyền
admin tổng quét làm quyền thay thế (khai báo tại `SeedCatalog`, hằng số dùng chung ở
`NotificationPermissions`):

| Mã quyền | Scope | Cho ai | Cho phép |
|---|---|---|---|
| `notification.templates.system.manage` | global | `admin` | Đọc/cài đặt template thông báo hệ thống |
| `notification.templates.event-defaults.manage` | global | `admin` | Đọc/cài đặt template mặc định cho thông báo sự kiện |
| `notification.templates.event.manage` | organization | `organizer`, `org_owner` | Đọc/cài đặt template thông báo sự kiện cho event trong phạm vi được quản lý |

Ban tổ chức **cố ý không** có hai mã global: đó là cấu hình toàn hệ thống của admin.

**Backend là nơi kiểm soát truy cập.** `NotificationConfigController` hỏi
`IAuthorizationDecisionService` theo đúng phạm vi trước khi đọc/ghi và trả **403** khi:

1. thiếu quyền của phạm vi đang truy cập, hoặc
2. ở phạm vi `EventSpecific` mà event không thuộc tổ chức sở hữu của header
   `X-Organization-Id`.

Điểm (2) là bắt buộc: `AuthorizationDecisionService` chỉ kiểm quyền theo
`(userId, orgId)` lấy từ header, nên nếu chỉ dựa vào nó thì người gọi gõ
`X-Organization-Id` của tổ chức mình rồi trỏ tới event của tổ chức khác vẫn lọt. Vì vậy
controller so thêm `Event.OrganizationId` (đọc qua contract `ICatalogEventReader`).

`TemplatesController` (CRUD template phạm vi hệ thống) trước đây chỉ có `[Authorize]` —
bất kỳ tài khoản nào đã đăng nhập cũng tạo/sửa được template. Nay gắn
`[RequirePermission("notification.templates.system.manage")]`.

## 3. Chọn template khi gửi

`NotificationTemplateResolver` đọc DB mỗi lần dispatch (không cache — cấu hình vừa lưu
phải có hiệu lực ngay). Thứ tự:

**Thông báo sự kiện** (`eventId != null`)

1. Template riêng của ban tổ chức cho đúng event (`EventSpecific`).
2. Template mặc định của admin cho key đó (`EventDefault`).
3. `NotificationFallbackDefaults` — nội dung dự phòng theo đúng loại thông báo.

**Thông báo hệ thống** (`eventId == null`)

Chỉ đọc cấu hình hệ thống (`System`). Template sự kiện không bao giờ áp dụng cho thông
báo hệ thống và ngược lại.

**Tắt có chủ ý.** Nếu dòng cấu hình của tầng đang xét tồn tại nhưng `IsActive = false`,
đó là quyết định có chủ ý của người quản trị: **không gửi key đó và không rơi xuống tầng
dưới** (`NotificationSuppressedException`). Consumer outbox bắt exception này và coi như
xử lý xong — nếu để lọt, worker sẽ retry rồi quarantine một message vốn chỉ bị bỏ qua.

Việc chọn template diễn ra ở **backend tại thời điểm dispatch**; không tin template key
hay nội dung template do client gửi trong request booking.

## 4. Luồng nghiệp vụ đã nối

Đi qua **outbox**, không gọi thẳng trong luồng thanh toán:

```
PaymentSettlementService (trong transaction thanh toán)
  └─ outbox "payment.confirmed" → PaymentConfirmedConsumer (Ticketing phát hành vé)
       └─ cùng transaction: outbox "ticket.issued"
            └─ BookingSucceededNotificationConsumer → booking.succeeded email + QR từng vé
  └─ outbox "payment.late_success_refund_pending" → BookingFailedNotificationConsumer → booking.failed
```

- Lỗi gửi thông báo **không** làm sai trạng thái booking/thanh toán: message chỉ tồn tại
  sau khi transaction commit, consumer chạy ở scope riêng.
- `ticket.issued` được ghi chung transaction với các vé đã phát hành; Notification không dựa
  vào thứ tự consumer `payment.confirmed` và không đọc DbContext của Ticketing.
- Idempotency: inbox khoá theo `(consumer, messageId)` và notification ID xác định từ order;
  email thành công không gửi lại khi outbox retry. Lỗi gửi thì worker retry theo backoff.
- Payload outbox chỉ mang `orderId`. **Người nhận, sự kiện, suất diễn, hạng vé, số vé và
  tiền đều đọc lại qua contracts**; Ticketing cấp token QR trong kết quả in-process từ đúng
  `TicketQrSigner`. QR PNG chỉ nằm trong bộ nhớ và attachment của request gửi email; HTML và
  notification không lưu token hoặc Base64 ảnh. Banner sự kiện dùng `EventBannerUrl` trỏ tới
  thumbnail công khai.

Biến dựng ở backend: `BookingCode`, `OrderCode`, `EventName`, `ShowName`, `Quantity`,
`TotalAmount`, `Currency`, `TicketListHtml`, `EventBannerUrl` (và `Reason` cho `booking.failed`). Tập biến khai báo trong
`NotificationKeyCatalog` là nguồn sự thật; template dùng biến ngoài tập này bị từ chối khi
lưu, và preview chỉ nhận các biến đã khai báo.

## 5. API

| Method | Path | Quyền theo `scope` |
|---|---|---|
| GET | `/api/notification-config/keys` | Bất kỳ quyền thông báo nào (chỉ trả key + quyền, không trả nội dung) |
| GET | `/api/notification-config/events` | `…event.manage` + header tổ chức |
| GET | `/api/notification-config/config` | Quyền của `scope` đang truy cập |
| PUT | `/api/notification-config/config` | Quyền của `scope` đang truy cập |
| POST | `/api/notification-config/config/preview` | Quyền của `scope` đang truy cập |

`scope`: `0` = System, `1` = EventDefault, `2` = EventSpecific (bắt buộc có `eventId`).

## 6. Migration

`20261004104706_AddNotificationTemplateScopes` — an toàn với dữ liệu cũ:

- thêm cột `Scope` (mặc định `0` = System) và `EventId` (nullable) cho
  `NotificationTemplates`; template đã có tự động thành phạm vi hệ thống, nội dung giữ nguyên;
- thay unique index `IX_NotificationTemplates_Code` bằng **hai partial unique index**
  `(Code, Scope) WHERE EventId IS NULL` và `(Code, Scope, EventId) WHERE EventId IS NOT NULL`
  — Postgres coi NULL là khác nhau trong UNIQUE thường nên một index chung không đủ;
- thêm index phụ `(Scope, EventId)`.

Không xóa template nào. `Down` khôi phục lại unique index cũ.
