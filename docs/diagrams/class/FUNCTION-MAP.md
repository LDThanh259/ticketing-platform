# Chức năng → lớp và trang sơ đồ

Bảng này nối 48 use case đã có với các lớp/module implementation trong bộ class diagram. Các chức năng còn lại trong production (media, notification, hệ thống, hạ tầng) có trong mục lục module bên dưới và TYPE-INDEX; không giới hạn class diagram vào 48 use case ban đầu.

Mỗi file nhiều page; số trang dưới đây là tab mang tiền tố số tương ứng. Với lớp có nhiều partial declaration, xem `all_declarations` trong TYPE-INDEX. Bảng chỉ dẫn tới lớp chứa xử lý hoặc trang UI, không biến DTO thành lớp xử lý nghiệp vụ.

| Use case | Chức năng | Lớp/module và page |
|---|---|---|
| **UC00-01** | Khám phá sự kiện | [EventsController](class-02-catalog.drawio) · trang 7 |
| **UC00-02** | Đăng ký và đăng nhập | [AccountController](class-01-identity.drawio) · trang 2<br>[AuthController](class-01-identity.drawio) · trang 6 |
| **UC00-03** | Đặt và thanh toán vé | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8<br>[PaymentEndpoints](class-06-payment.drawio) · trang 4 |
| **UC00-04** | Xem đơn và vé QR | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8<br>[TicketingEndpoints](class-07-ticketing.drawio) · trang 2 |
| **UC00-05** | Quản lý sự kiện và bán vé | [EventsController](class-02-catalog.drawio) · trang 7<br>[OrganizerEventReportsController](class-11-api.drawio) · trang 7 |
| **UC00-06** | Quản lý đội ngũ và cổng | [AdminOrgsController](class-01-identity.drawio) · trang 4<br>[AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC00-07** | Soát vé tại cổng | [AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC00-08** | Quản trị và duyệt sự kiện | [EventsController](class-02-catalog.drawio) · trang 7<br>[AdminRolesController](class-01-identity.drawio) · trang 5 |
| **UC00-09** | Xử lý tài chính | [PaymentEndpoints](class-06-payment.drawio) · trang 4<br>[EventPayoutsController](class-11-api.drawio) · trang 1 |
| **UC00-10** | Gửi email vé | [BookingFailedNotificationConsumer](class-10-notification.drawio) · trang 15<br>[BookingOutboxPayload](class-10-notification.drawio) · trang 16<br>[BookingSucceededNotificationConsumer](class-10-notification.drawio) · trang 15<br>[EmailSendPacer](class-10-notification.drawio) · trang 29<br>[EmailService](class-10-notification.drawio) · trang 29 |
| **UC01-01** | Duyệt và xem sự kiện | [EventsController](class-02-catalog.drawio) · trang 7 |
| **UC01-02** | Chọn suất diễn, ghế hoặc số lượng vé | [EventDetailPage.tsx «module»](class-15-frontend.drawio) · trang 104 |
| **UC01-03** | Giữ chỗ vé | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8<br>[CreateHoldHandler](class-05-booking.drawio) · trang 14 |
| **UC01-04** | Xem báo giá và phí | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8 |
| **UC01-05** | Tạo đơn mua vé | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8<br>[CreateOrderHandler](class-05-booking.drawio) · trang 16 |
| **UC01-06** | Thanh toán đơn vé | [PaymentEndpoints](class-06-payment.drawio) · trang 4 |
| **UC01-07** | Xem đơn hàng | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8 |
| **UC01-08** | Xem vé và mã QR | [TicketingEndpoints](class-07-ticketing.drawio) · trang 2 |
| **UC01-09** | Hủy giữ chỗ hoặc đơn chờ thanh toán | [BookingPublicEndpoints](class-05-booking.drawio) · trang 8 |
| **UC01-10** | Gửi email vé đã phát hành | [BookingFailedNotificationConsumer](class-10-notification.drawio) · trang 15<br>[BookingOutboxPayload](class-10-notification.drawio) · trang 16<br>[BookingSucceededNotificationConsumer](class-10-notification.drawio) · trang 15<br>[EmailSendPacer](class-10-notification.drawio) · trang 29<br>[EmailService](class-10-notification.drawio) · trang 29 |
| **UC02-01** | Tạo và cập nhật sự kiện | [EventsController](class-02-catalog.drawio) · trang 7 |
| **UC02-02** | Quản lý suất diễn | [ShowsController](class-02-catalog.drawio) · trang 7 |
| **UC02-03** | Quản lý hạng vé | [TicketTypesController](class-02-catalog.drawio) · trang 8 |
| **UC02-04** | Thiết kế và lưu sơ đồ ghế | [VenueMapsController](class-03-mapdefinition.drawio) · trang 3<br>[MapEditorPage.tsx «module»](class-15-frontend.drawio) · trang 114 |
| **UC02-05** | Tạo phiên bản sơ đồ và gán cho suất diễn | [VenueMapsController](class-03-mapdefinition.drawio) · trang 3<br>[ShowsController](class-02-catalog.drawio) · trang 7 |
| **UC02-06** | Gửi duyệt sự kiện | [EventsController](class-02-catalog.drawio) · trang 7 |
| **UC02-07** | Quản lý đơn hàng sự kiện | [OrderOperationsController](class-11-api.drawio) · trang 4 |
| **UC02-08** | Xem báo cáo doanh thu và người tham dự | [OrganizerEventReportsController](class-11-api.drawio) · trang 7 |
| **UC02-09** | Quản lý thành viên và quyền tổ chức | [AdminOrgsController](class-01-identity.drawio) · trang 4 |
| **UC02-10** | Hủy sự kiện | [EventsController](class-02-catalog.drawio) · trang 7 |
| **UC03-01** | Xem suất và cổng được phân công | [AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC03-02** | Quét QR và ghi nhận check-in | [AdmissionEndpoints](class-08-admission.drawio) · trang 4<br>[StaffScannerPage.tsx «module»](class-15-frontend.drawio) · trang 134 |
| **UC03-03** | Kiểm tra chữ ký và trạng thái vé | [AdmissionJson](class-08-admission.drawio) · trang 11<br>[CheckInService](class-08-admission.drawio) · trang 10 |
| **UC03-04** | Tải dữ liệu và soát vé ngoại tuyến | [AdmissionEndpoints](class-08-admission.drawio) · trang 4<br>[offlineScanner.ts «module»](class-15-frontend.drawio) · trang 198 |
| **UC03-05** | Đồng bộ và xem kết quả soát vé ngoại tuyến | [AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC03-06** | Phân công hoặc thu hồi quyền soát vé | [AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC03-07** | Tạo và xem cổng soát vé | [AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC03-08** | Kích hoạt hoặc vô hiệu hóa cổng | [AdmissionEndpoints](class-08-admission.drawio) · trang 4 |
| **UC03-09** | Xem báo cáo vận hành check-in | [OrganizerEventReportsController](class-11-api.drawio) · trang 7<br>[OrganizerGatesPage.tsx «module»](class-15-frontend.drawio) · trang 118 |
| **UC04-01** | Duyệt hoặc từ chối sự kiện | [EventsController](class-02-catalog.drawio) · trang 7 |
| **UC04-02** | Quản lý tài khoản và phiên đăng nhập | [AdminUsersController](class-01-identity.drawio) · trang 5 |
| **UC04-03** | Quản lý vai trò và quyền | [AdminRolesController](class-01-identity.drawio) · trang 5 |
| **UC04-04** | Tra cứu đơn và xác nhận thanh toán thủ công | [OrderOperationsController](class-11-api.drawio) · trang 4 |
| **UC04-05** | Đối soát thanh toán và xử lý ngoại lệ | [PaymentEndpoints](class-06-payment.drawio) · trang 4<br>[OrderOperationsController](class-11-api.drawio) · trang 4 |
| **UC04-06** | Hoàn tiền giao dịch | [PaymentEndpoints](class-06-payment.drawio) · trang 4 |
| **UC04-07** | Cấu hình chính sách phí | [FeePoliciesController](class-11-api.drawio) · trang 2 |
| **UC04-08** | Đối soát và ghi nhận chi trả cho ban tổ chức | [EventPayoutsController](class-11-api.drawio) · trang 1 |
| **UC04-09** | Xem báo cáo hoàn tiền và tài chính | [PaymentEndpoints](class-06-payment.drawio) · trang 4<br>[EventPayoutsController](class-11-api.drawio) · trang 1 |

## Toàn bộ API và thành phần tiếp nhận chức năng

Các lớp dưới đây giữ nguyên toàn bộ phương thức trong sơ đồ. Đây là danh sách lớp có tên Controller/Endpoints, không phải cam kết mọi route được bật ở deployment. Các worker/consumer/service khác tra cứu trực tiếp trong TYPE-INDEX và README.

| Module | API class | File và page |
|---|---|---|
| Admission | `AdmissionEndpoints` | [class-08-admission.drawio](class-08-admission.drawio) · trang 4 |
| Api | `EventPayoutsController` | [class-11-api.drawio](class-11-api.drawio) · trang 1 |
| Api | `FeePoliciesController` | [class-11-api.drawio](class-11-api.drawio) · trang 2 |
| Api | `HealthController` | [class-11-api.drawio](class-11-api.drawio) · trang 2 |
| Api | `ObjectsController` | [class-11-api.drawio](class-11-api.drawio) · trang 3 |
| Api | `OrderOperationsController` | [class-11-api.drawio](class-11-api.drawio) · trang 4 |
| Api | `OrganizerEventAnalyticsController` | [class-11-api.drawio](class-11-api.drawio) · trang 4 |
| Api | `OrganizerEventReportsController` | [class-11-api.drawio](class-11-api.drawio) · trang 7 |
| Api | `OrganizerPayoutsController` | [class-11-api.drawio](class-11-api.drawio) · trang 12 |
| Api | `OutboxController` | [class-11-api.drawio](class-11-api.drawio) · trang 12 |
| Booking | `BookingInternalEndpoints` | [class-05-booking.drawio](class-05-booking.drawio) · trang 7 |
| Booking | `BookingPublicEndpoints` | [class-05-booking.drawio](class-05-booking.drawio) · trang 8 |
| Catalog | `EventsController` | [class-02-catalog.drawio](class-02-catalog.drawio) · trang 7 |
| Catalog | `ShowsController` | [class-02-catalog.drawio](class-02-catalog.drawio) · trang 7 |
| Catalog | `TicketTypesController` | [class-02-catalog.drawio](class-02-catalog.drawio) · trang 8 |
| Catalog | `VenuesController` | [class-02-catalog.drawio](class-02-catalog.drawio) · trang 8 |
| Identity | `AccountController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 2 |
| Identity | `AdminOrganizationsController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 3 |
| Identity | `AdminOrgsController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 4 |
| Identity | `AdminProfileSyncController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 4 |
| Identity | `AdminRolesController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 5 |
| Identity | `AdminUsersController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 5 |
| Identity | `AuditController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 5 |
| Identity | `AuthController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 6 |
| Identity | `MyOrganizationsController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 6 |
| Identity | `OpenIddictController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 6 |
| Identity | `OrgController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 6 |
| Identity | `OrganizationReferencesController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 6 |
| Identity | `SessionController` | [class-01-identity.drawio](class-01-identity.drawio) · trang 7 |
| Inventory | `InventoryEndpoints` | [class-04-inventory.drawio](class-04-inventory.drawio) · trang 2 |
| MapDefinition | `VenueMapsController` | [class-03-mapdefinition.drawio](class-03-mapdefinition.drawio) · trang 3 |
| Media | `AdminMediaController` | [class-09-media.drawio](class-09-media.drawio) · trang 5 |
| Media | `LargeMediaUploadController` | [class-09-media.drawio](class-09-media.drawio) · trang 5 |
| Media | `MediaController` | [class-09-media.drawio](class-09-media.drawio) · trang 5 |
| Notification | `DeviceTokensController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 8 |
| Notification | `NotificationConfigController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 8 |
| Notification | `NotificationQueryController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 9 |
| Notification | `NotificationsController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 9 |
| Notification | `PreferencesController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 9 |
| Notification | `SignalRInternalController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 10 |
| Notification | `TemplatesController` | [class-10-notification.drawio](class-10-notification.drawio) · trang 10 |
| Payment | `PaymentEndpoints` | [class-06-payment.drawio](class-06-payment.drawio) · trang 4 |
| Payment | `SimulatedPayPalWebhookEndpoints` | [class-06-payment.drawio](class-06-payment.drawio) · trang 5 |
| Ticketing | `TicketingEndpoints` | [class-07-ticketing.drawio](class-07-ticketing.drawio) · trang 2 |
