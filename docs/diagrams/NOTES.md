# Ghi chú, truy vết và giới hạn

Ngày đối chiếu: **27/10/2026**. Working tree lúc bắt đầu sạch; HEAD **26abe76**. Phạm vi đọc là `production/` và cấu hình composition/deployment tương ứng; `poC/`, `spikes/` và kế hoạch cũ không được xem là bằng chứng cho luồng production.

## Quyết định mô hình hóa và điểm cần xác nhận

1. **Hiện trạng code là phạm vi sơ đồ.** `docs/use_case.md` là capability map mục tiêu, không cam kết các tính năng như MoMo, ZaloPay, chuyển nhượng vé, Apple/Google Wallet, gợi ý cá nhân hóa hoặc mọi workflow KYC đều đã có. Không thêm các chức năng đó khi chưa tìm được endpoint/UI/handler phục vụ phạm vi yêu cầu.
2. **Xác thực hiện tại là Identity + OpenIddict + BFF.** Tài liệu `docs/security/authentication-authorization.md` còn nói Keycloak. `AuthController`, `OpenIddictController`, `AccountService`, `SessionService`, `IdentityModuleExtensions` và ADR-011 xác nhận luồng hiện tại. Có đường legacy/import; không vẽ Keycloak như dependency bắt buộc.
3. **Mua vé cần đăng nhập.** `BookingPublicEndpoints.MapBookingPublicEndpoints` gọi `RequireAuthorization()` trên `/api/booking`; khách chỉ duyệt catalog/đăng ký/đăng nhập. Không có guest checkout trong sơ đồ.
4. **Frontend có kiểu OrderStatusName cũ.** `shared/bookingApi.ts` vẫn liệt kê `Cancelled` và thiếu `Refunded`/`RefundPending`. Enum backend và constraint hiện tại là `PendingPayment`, `Paid`, `Expired`, `LateSuccessRefundPending`, `Refunded`, `RefundPending`. Sơ đồ theo backend; hủy đơn đang chờ thanh toán dùng `Expired`. Chỉ ghi nhận mâu thuẫn, không sửa code.
5. **Hold và Order không chuyển trạng thái cùng lúc checkout.** Hold có `Active`, `Converted`, `Expired`, `Cancelled`. `CreateOrderHandler` tạo order `PendingPayment` và kế thừa deadline, không gia hạn TTL, không chuyển hold. `BookingPaymentState.MarkPaidAsync` mới đổi hold thành `Converted` và order thành `Paid`.
6. **Hết hạn không có một worker cập nhật mọi bảng.** `HoldExpiryWorker` trả ghế; `GaHoldExpiryWorker` trả sức chứa GA; `OrderExpiryWorker` cập nhật đơn. Không tìm thấy sweep chung cập nhật `booking.holds.Status` trong luồng này; `BookingQueries` tính effective hold `Expired` từ deadline, một số đường cancel có persist trạng thái riêng. Không vẽ việc sweep ghi `Hold=Expired` hàng loạt.
7. **Thanh toán không dựa vào browser return.** VNPAY IPN được kiểm chữ ký, tiền, merchant, reference; dữ liệu implementation đọc từ query ngay cả route có hỗ trợ POST. PayPal browser capture không tự ghi Paid; webhook/provider query xác minh mới settlement. IPN thất bại hợp lệ được ghi dấu rồi ACK, không tự đặt một trạng thái `PaymentStatus.Failed` vốn không tồn tại.
8. **VNPAY phụ thuộc feature flag; PayPal phụ thuộc provider/currency/config.** VNPAY route chỉ map khi `Payment:Vnpay:Enabled=true`. Không khẳng định sandbox/live hay credential hoạt động. Có `IPaymentProvider`/PayPal refund; không suy diễn VNPAY có cùng luồng hoàn tiền. Cần chủ project xác nhận cấu hình provider và môi trường nếu muốn sơ đồ deployment cụ thể.
9. **Phát hành vé qua queue riêng.** Registration hiện tại dùng `PaymentConfirmedOutboxPublisher`, không dùng `PaymentConfirmedConsumer` legacy để cấp vé trong API. Queue mặc định `ticketing.ticket-issuance`, retry `ticketing.ticket-issuance.retry`, DLQ `ticketing.ticket-issuance.dlq`; queue đổi được qua cấu hình. `ticketing.payment.events` là feed tùy chọn khác, không thay thế queue phát hành vé.
10. **Vé và QR là hai thời điểm khác nhau.** `TicketIssuer` lưu vé `Issued` rồi ghi `ticket.issued`. `TicketDeliveryReader`/query QR mới gọi signer để tạo token giao vé. Email được gửi sau `ticket.issued` qua `BookingSucceededNotificationConsumer` → `NotificationService` → `EmailService` (Brevo API v3). Không vẽ token QR được lưu cùng lúc INSERT ticket. Email hỏng không rollback giao dịch mua vé đã commit.
11. **Không có TicketStatus.CheckedIn.** Vé có `Issued`/`Revoked`; Admission lưu `CheckIn(Outcome=Accepted)` riêng và unique `TicketId` ngăn nhận trùng. Không đổi trạng thái ticket sang Used/CheckedIn trong sequence.
12. **Thu hồi vé đã check-in: comment cũ lệch implementation.** Comment ở `PaymentRefundedConsumer` nói bỏ qua vé đã check-in/chưa chốt. `TicketRevoker.RevokeOrderCoreAsync` và registration hiện tại thực tế thu hồi, tăng TokenVersion và ghi `ticket.revoked_after_checkin` cùng transaction. Request refund ban đầu chặn vé đã dùng nếu chưa có override + lý do; sau khi tiền hoàn được xác minh, xử lý sự kiện vẫn thu hồi. Sơ đồ theo implementation.
13. **Hoàn tiền không trả tồn kho để bán lại.** `ApplyVerifiedRefundAsync` ghi rõ policy không mở lại inventory. Khi còn một Paid attempt khác, `OrderRemainsPaid=true`, order vẫn Paid và consumer không thu hồi vé. Đây là hành vi code đã thấy, không phải giả định nghiệp vụ mới.
14. **Chi trả là ghi nhận nghiệp vụ.** `EventPayoutsController` có reconcile/schedule/confirm, đối chiếu snapshot/version và audit; runbook nói khoản chuyển tiền được thực hiện bên ngoài. Không vẽ API ngân hàng chuyển tiền tự động.
15. **Duyệt sự kiện có hai chế độ.** `Catalog:AutoApproveEvents=false` trong appsettings đã đọc; khi false, submit sang PendingReview và admin review. Khi true, submit có thể publish ngay. Từ chối review đưa event về Draft, không có enum Rejected. Review kiểm tra permission, MFA, ExpectedUpdatedAt và lặp guard/map validation trong transaction repository.
16. **Sơ đồ ghế production nằm ở EventDetailPage.** `map/SeatingMapPage.tsx` là trang benchmark sinh ghế mẫu; không dùng nó làm nguồn cho mua vé thực. `EventDetailPage.startCheckout` gọi `bookingApi.createHold` và chuyển tới CheckoutPage; EventDetailPage cũng dùng availability realtime. Các sơ đồ đã dùng đúng đường này.
17. **Offline có implementation riêng.** Admission có bundle, ticket-changes, sync/status và frontend có `offlineScanner.ts`; vì thế UC-03 có chức năng ngoại tuyến. SEQ-05 chỉ mô tả check-in online. README Android WebView cũ nói luôn cần live response không đủ để phủ nhận code offline hiện tại.
18. **Redis và MinIO không được chèn vào giao dịch vé theo phỏng đoán.** Session BFF relational dùng PostgresSessionStore; giữ chỗ và khóa nguồn sự thật ở PostgreSQL; availability dùng PostgreSQL NOTIFY → listener → SignalR (còn fanout SSE legacy). Redis/cache và MinIO/media có trong project nhưng không có lời gọi bắt buộc đã xác minh cần thêm vào bảy sequence này. Thông báo giữ ghế reserved thực hiện sau commit; thông báo GA có thể được phát trong transaction và chỉ được PostgreSQL giao sau commit.
19. **Năm actor là nhóm nghiệp vụ.** Quyền thực tế là permission + scope, không phải mọi thành viên thuộc cùng nhãn actor đều được làm mọi use case. Email là actor hệ thống ngoài (Brevo), không phải người dùng đăng nhập. Chưa giả định quy ước giảng viên/công ty hoặc môi trường triển khai cụ thể.

Không có luồng sequence nào trong danh sách yêu cầu phải bỏ qua: cả **7 luồng** đều có implementation làm căn cứ. Không mở rộng thêm sequence cho toàn bộ luồng ngoại tuyến, mọi nhánh reconciliation, media hoặc payout vì ngoài danh sách yêu cầu. Các lời gọi HTTP trả về lỗi kết thúc request; những đoạn có chú thích “request mới” hoặc “chỉ khi có event” là đoạn tiếp diễn có điều kiện, không phải gọi tiếp sau lỗi.

## Trạng thái, event và queue đã dùng

| Loại | Tên theo source | Căn cứ |
|---|---|---|
| HoldStatus | `Active; Converted; Expired; Cancelled` | [HoldStatus.cs](../../production/backend/src/Modules/Ticketing.Booking/Domain/HoldStatus.cs) — `HoldStatus` |
| OrderStatus | `PendingPayment; Paid; Expired; LateSuccessRefundPending; Refunded; RefundPending` | [OrderStatus.cs](../../production/backend/src/Modules/Ticketing.Booking/Domain/OrderStatus.cs) — `OrderStatus` |
| PaymentStatus | `Pending; Paid; Expired; Refunded; UnknownPendingReconciliation` | [PaymentStatus.cs](../../production/backend/src/Modules/Ticketing.Payment/Domain/PaymentStatus.cs) — `PaymentStatus` |
| TicketStatus | `Issued; Revoked` | [TicketStatus.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Domain/TicketStatus.cs) — `TicketStatus` |
| EventStatus | `Draft; PendingReview; Published; Completed; Cancelled` | [CatalogEnums.cs](../../production/backend/src/Modules/Ticketing.Catalog/Domain/Enums/CatalogEnums.cs) — `EventStatus` |
| ShowStatus / TicketTypeStatus | `Scheduled/Ongoing/Completed/Cancelled; Scheduled/OnSale/SoldOut/Closed` | [CatalogEnums.cs](../../production/backend/src/Modules/Ticketing.Catalog/Domain/Enums/CatalogEnums.cs) — `ShowStatus / TicketTypeStatus` |
| CheckIn | `Accepted; WrongShow/AlreadyUsed là kết quả xử lý riêng` | [CheckInService.cs](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs) — `CheckInOutcomeResult` |
| Payment events | `payment.confirmed; payment.late_success_refund_pending; payment.refunded` | [PaymentSettlementService.cs](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) — `outbox.WriteAsync` |
| Refund request event | `payment.refund_requested` | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `Refund` |
| Ticket event | `ticket.issued` | [TicketIssuer.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs) — `IssueCoreAsync` |
| Catalog events | `catalog.event.published; catalog.event.rejected` | [CatalogEventTypes.cs](../../production/backend/src/Ticketing.Core/Contracts/IntegrationEvents/CatalogEventTypes.cs) — `CatalogEventTypes` |
| RabbitMQ | `ticketing.ticket-issuance; ticketing.ticket-issuance.retry; ticketing.ticket-issuance.dlq` | [TicketIssuanceRabbitOptions.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuanceRabbitOptions.cs) — `TicketIssuanceRabbitOptions` |
| Realtime | `inventory_availability; availability:show:{showId:N}; AvailabilityBatch` | [SignalRAvailabilityPublisher.cs](../../production/backend/src/Modules/Ticketing.Inventory/Realtime/SignalRAvailabilityPublisher.cs) — `PublishAsync / GroupName` |

## Truy vết từng use case

Mỗi hàng tương ứng đúng một ellipse có mã trên diagram. Endpoint tham số rút gọn bỏ `:guid`; prefix đầy đủ nằm trong controller/route registration được liên kết. Nhãn quản lý gộp CRUD chỉ biểu diễn các thao tác liệt kê trong căn cứ.

| Diagram / mã UC | Use case | Endpoint, UI hoặc handler cụ thể |
|---|---|---|
| `uc-00-tong-quan` / **UC00-01** | Khám phá sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `GetPublicEvents / GetPublicEvent` |
| `uc-00-tong-quan` / **UC00-02** | Đăng ký và đăng nhập | [AccountController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs) — `Register / Login`<br>[AuthController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs) — `Login / Callback` |
| `uc-00-tong-quan` / **UC00-03** | Đặt và thanh toán vé | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `MapBookingPublicEndpoints`<br>[PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `MapPaymentEndpoints` |
| `uc-00-tong-quan` / **UC00-04** | Xem đơn và vé QR | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `GetOrderAsync`<br>[TicketingEndpoints.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs) — `MapTicketingEndpoints` |
| `uc-00-tong-quan` / **UC00-05** | Quản lý sự kiện và bán vé | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `CreateEvent / SubmitEvent`<br>[OrganizerEventReportsController.cs](../../production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs) — `GetOverview` |
| `uc-00-tong-quan` / **UC00-06** | Quản lý đội ngũ và cổng | [AdminOrgsController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs) — `List / Add`<br>[AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `GrantAssignmentAsync / CreateGateAsync` |
| `uc-00-tong-quan` / **UC00-07** | Soát vé tại cổng | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `CheckInAsync` |
| `uc-00-tong-quan` / **UC00-08** | Quản trị và duyệt sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `ReviewEvent`<br>[AdminRolesController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs) — `ListRoles` |
| `uc-00-tong-quan` / **UC00-09** | Xử lý tài chính | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `Refund / ReconcileManualReview`<br>[EventPayoutsController.cs](../../production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs) — `Confirm` |
| `uc-00-tong-quan` / **UC00-10** | Gửi email vé | [BookingNotificationConsumer.cs](../../production/backend/src/Modules/Ticketing.Notification/Application/BookingNotificationConsumer.cs) — `BookingSucceededNotificationConsumer.HandleAsync`<br>[EmailService.cs](../../production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs) — `SendEmailAsync` |
| `uc-01-mua-ve` / **UC01-01** | Duyệt và xem sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `GET /api/catalog/events; GET /api/catalog/events/{id}` |
| `uc-01-mua-ve` / **UC01-02** | Chọn suất diễn, ghế hoặc số lượng vé | [EventDetailPage.tsx](../../production/frontend/src/catalog/EventDetailPage.tsx) — `EventDetailPage / startCheckout` |
| `uc-01-mua-ve` / **UC01-03** | Giữ chỗ vé | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `POST /api/booking/holds`<br>[CreateHoldHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs) — `HandleAsync` |
| `uc-01-mua-ve` / **UC01-04** | Xem báo giá và phí | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `GET /api/booking/holds/{id}/quote` |
| `uc-01-mua-ve` / **UC01-05** | Tạo đơn mua vé | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `POST /api/booking/orders`<br>[CreateOrderHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs) — `HandleAsync` |
| `uc-01-mua-ve` / **UC01-06** | Thanh toán đơn vé | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `POST /api/payments/attempts; POST /api/payments/paypal/attempts; POST /api/payments/paypal/capture` |
| `uc-01-mua-ve` / **UC01-07** | Xem đơn hàng | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `GET /api/booking/orders; GET /api/booking/orders/{id}` |
| `uc-01-mua-ve` / **UC01-08** | Xem vé và mã QR | [TicketingEndpoints.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs) — `GET /api/v1/me/tickets; GET /api/v1/me/tickets/{ticketId}/qr` |
| `uc-01-mua-ve` / **UC01-09** | Hủy giữ chỗ hoặc đơn chờ thanh toán | [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `DELETE /api/booking/holds/{id}; POST /api/booking/orders/{id}/cancel` |
| `uc-01-mua-ve` / **UC01-10** | Gửi email vé đã phát hành | [BookingNotificationConsumer.cs](../../production/backend/src/Modules/Ticketing.Notification/Application/BookingNotificationConsumer.cs) — `BookingSucceededNotificationConsumer.HandleAsync`<br>[EmailService.cs](../../production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs) — `SendEmailAsync` |
| `uc-02-quan-ly-su-kien` / **UC02-01** | Tạo và cập nhật sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `POST /api/catalog/events; PUT /api/catalog/events/{id}` |
| `uc-02-quan-ly-su-kien` / **UC02-02** | Quản lý suất diễn | [ShowsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs) — `CreateShow / CancelShow / AssignMapVersion` |
| `uc-02-quan-ly-su-kien` / **UC02-03** | Quản lý hạng vé | [TicketTypesController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs) — `CreateTicketType / UpdateTicketType / CloseTicketType` |
| `uc-02-quan-ly-su-kien` / **UC02-04** | Thiết kế và lưu sơ đồ ghế | [VenueMapsController.cs](../../production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs) — `PUT /api/map/venues/{venueId}`<br>[MapEditorPage.tsx](../../production/frontend/src/map/MapEditorPage.tsx) — `MapEditorPage` |
| `uc-02-quan-ly-su-kien` / **UC02-05** | Tạo phiên bản sơ đồ và gán cho suất diễn | [VenueMapsController.cs](../../production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs) — `POST /api/map/venues/{venueId}/versions`<br>[ShowsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs) — `POST /api/catalog/shows/{showId}/map-version` |
| `uc-02-quan-ly-su-kien` / **UC02-06** | Gửi duyệt sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `POST /api/catalog/events/{id}/submit` |
| `uc-02-quan-ly-su-kien` / **UC02-07** | Quản lý đơn hàng sự kiện | [OrderOperationsController.cs](../../production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs) — `GET /api/catalog/events/mine/{eventId}/orders; manual-payment / issue-tickets / reconcile-payment` |
| `uc-02-quan-ly-su-kien` / **UC02-08** | Xem báo cáo doanh thu và người tham dự | [OrganizerEventReportsController.cs](../../production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs) — `GET overview; GET attendees; GET reports/revenue` |
| `uc-02-quan-ly-su-kien` / **UC02-09** | Quản lý thành viên và quyền tổ chức | [AdminOrgsController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs) — `/api/v1/orgs/{orgId}/members; {userId}/roles; {userId}/permissions` |
| `uc-02-quan-ly-su-kien` / **UC02-10** | Hủy sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `POST /api/catalog/events/{id}/cancel` |
| `uc-03-soat-ve` / **UC03-01** | Xem suất và cổng được phân công | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `GET /api/admission/my-check-in-scopes` |
| `uc-03-soat-ve` / **UC03-02** | Quét QR và ghi nhận check-in | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `POST /api/admission/check-ins`<br>[StaffScannerPage.tsx](../../production/frontend/src/scanner/StaffScannerPage.tsx) — `submitToken` |
| `uc-03-soat-ve` / **UC03-03** | Kiểm tra chữ ký và trạng thái vé | [CheckInService.cs](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs) — `ExecuteAsync: TicketQrVerifier.Verify / ticketGuard.LockAsync` |
| `uc-03-soat-ve` / **UC03-04** | Tải dữ liệu và soát vé ngoại tuyến | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `CreateOfflineBundleAsync / GetOfflineTicketChangesAsync`<br>[offlineScanner.ts](../../production/frontend/src/scanner/offlineScanner.ts) — `offline scanner queue` |
| `uc-03-soat-ve` / **UC03-05** | Đồng bộ và xem kết quả soát vé ngoại tuyến | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `POST /api/admission/offline-check-ins/sync; POST /api/admission/offline-check-ins/status` |
| `uc-03-soat-ve` / **UC03-06** | Phân công hoặc thu hồi quyền soát vé | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `POST /api/admission/internal/assignments; POST /api/admission/internal/assignments/{assignmentId}/revoke` |
| `uc-03-soat-ve` / **UC03-07** | Tạo và xem cổng soát vé | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `GET/POST /api/admission/internal/shows/{showId}/gates` |
| `uc-03-soat-ve` / **UC03-08** | Kích hoạt hoặc vô hiệu hóa cổng | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `POST /api/admission/internal/gates/{gateId}/activate; deactivate` |
| `uc-03-soat-ve` / **UC03-09** | Xem báo cáo vận hành check-in | [OrganizerEventReportsController.cs](../../production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs) — `GET /api/catalog/events/mine/{eventId}/overview`<br>[OrganizerGatesPage.tsx](../../production/frontend/src/organizer/OrganizerGatesPage.tsx) — `OrganizerGatesPage` |
| `uc-04-quan-tri-tai-chinh` / **UC04-01** | Duyệt hoặc từ chối sự kiện | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `POST /api/catalog/events/{id}/review` |
| `uc-04-quan-tri-tai-chinh` / **UC04-02** | Quản lý tài khoản và phiên đăng nhập | [AdminUsersController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs) — `/api/v1/identity/users: List / Update / Lock / Ban / RevokeSessions` |
| `uc-04-quan-tri-tai-chinh` / **UC04-03** | Quản lý vai trò và quyền | [AdminRolesController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs) — `/api/v1/identity: roles / permissions / user roles` |
| `uc-04-quan-tri-tai-chinh` / **UC04-04** | Tra cứu đơn và xác nhận thanh toán thủ công | [OrderOperationsController.cs](../../production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs) — `GET /api/admin/orders; POST /api/admin/orders/{orderId}/manual-payment` |
| `uc-04-quan-tri-tai-chinh` / **UC04-05** | Đối soát thanh toán và xử lý ngoại lệ | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `GET /api/admin/payment-exceptions; POST /api/admin/payment-exceptions/{id}/reconcile`<br>[OrderOperationsController.cs](../../production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs) — `POST /api/admin/orders/{orderId}/reconcile-payment` |
| `uc-04-quan-tri-tai-chinh` / **UC04-06** | Hoàn tiền giao dịch | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `POST /api/admin/payments/{id}/refunds` |
| `uc-04-quan-tri-tai-chinh` / **UC04-07** | Cấu hình chính sách phí | [FeePoliciesController.cs](../../production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs) — `GET/POST /api/admin/fee-policies; PUT /{id}; POST /{id}/validate; POST /{id}/publish` |
| `uc-04-quan-tri-tai-chinh` / **UC04-08** | Đối soát và ghi nhận chi trả cho ban tổ chức | [EventPayoutsController.cs](../../production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs) — `/api/admin/financial/events/{eventId}/payout: reconcile / schedule / confirm` |
| `uc-04-quan-tri-tai-chinh` / **UC04-09** | Xem báo cáo hoàn tiền và tài chính | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `GET /api/admin/payments/refunds/daily`<br>[EventPayoutsController.cs](../../production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs) — `GET /api/admin/financial/events` |

## Truy vết sequence

Danh sách dưới đây liệt kê source của các lifeline. PostgreSQL được gộp thành một cột, không phải một lớp mới. Các tên operation nằm trên từng message trong `.drawio`.

### seq-01-dang-nhap-tao-phien

- [AuthLoginPanel.tsx](../../production/frontend/src/auth/AuthLoginPanel.tsx) — `handleCredentials / handleMfa`
- [AccountController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs) — `Login / VerifyLoginMfa / SignInAccountAsync`
- [AccountService.cs](../../production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs) — `LoginAsync / VerifyLoginMfaAsync`
- [AuthController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs) — `Login / Callback`
- [OpenIddictController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs) — `Authorize`
- [IdentityModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs) — `AddOpenIddict`
- [SessionService.cs](../../production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs) — `ExchangeCodeForSessionAsync`
- [SessionStore.cs](../../production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs) — `SaveAsync`

### seq-02-chon-ve-giu-cho-tao-don

- [EventDetailPage.tsx](../../production/frontend/src/catalog/EventDetailPage.tsx) — `startCheckout`
- [CheckoutPage.tsx](../../production/frontend/src/checkout/CheckoutPage.tsx) — `CheckoutPage`
- [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `MapBookingPublicEndpoints`
- [CreateHoldHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs) — `HandleAsync`
- [InventoryReservationService.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs) — `TryHoldSeatsAsync / TryHoldGaCapacityAsync`
- [CreateOrderHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs) — `HandleAsync / GetQuoteAsync`
- [AvailabilityNotifier.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/AvailabilityNotifier.cs) — `NotifyAsync`
- [BookingIdempotencyStore.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs) — `AcquireAsync / CompleteAsync`
- [BookingProblem.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs) — `status/error mapping`
- [BookingPaymentState.cs](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Services/BookingPaymentState.cs) — `MarkPaidAsync`

### seq-03-thanh-toan-callback-phat-hanh-ve

- [CheckoutPage.tsx](../../production/frontend/src/checkout/CheckoutPage.tsx) — `CheckoutPage`
- [PayPalReturnPage.tsx](../../production/frontend/src/payment/PayPalReturnPage.tsx) — `PayPalReturnPage`
- [OrderStatusCard.tsx](../../production/frontend/src/payment/OrderStatusCard.tsx) — `refresh`
- [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `CreateAttempt / CreatePayPalAttempt / VnpayIpn / PayPalWebhook`
- [VnpayAdapter.cs](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/VnpayAdapter.cs) — `Verify`
- [PayPalAdapter.cs](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/PayPalAdapter.cs) — `VerifyWebhookAsync`
- [PaymentSettlementService.cs](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) — `ApplyVerifiedPaymentSuccessAsync`
- [InventoryReservationService.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs) — `MarkSoldAsync`
- [OutboxWorker.cs](../../production/backend/src/Ticketing.Api/OutboxWorker.cs) — `ExecuteAsync`
- [RoutingOutboxPublisher.cs](../../production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs) — `PublishAsync`
- [PaymentConfirmedOutboxPublisher.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/PaymentConfirmedOutboxPublisher.cs) — `HandleAsync`
- [TicketIssuanceRabbitOptions.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuanceRabbitOptions.cs) — `Queue / RetryQueue / DeadLetterQueue`
- [PaymentConfirmedRabbitMqWorker.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Workers/PaymentConfirmedRabbitMqWorker.cs) — `IssueForPaidOrderAsync / BasicAckAsync`
- [TicketIssuer.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs) — `IssueCoreAsync`
- [BookingNotificationConsumer.cs](../../production/backend/src/Modules/Ticketing.Notification/Application/BookingNotificationConsumer.cs) — `HandleAsync / EventType = ticket.issued`
- [TicketDeliveryReader.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketDeliveryReader.cs) — `GetIssuedOrderTicketsAsync`
- [NotificationService.cs](../../production/backend/src/Modules/Ticketing.Notification/Application/Services/NotificationService.cs) — `SendEssentialEmailAsync`
- [EmailService.cs](../../production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs) — `SendEmailAsync`
- [BookingPaymentState.cs](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Services/BookingPaymentState.cs) — `MarkPaidAsync / MarkLateSuccessRefundPendingAsync`
- [TicketingModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs) — `AddOutboxConsumer<PaymentConfirmedOutboxPublisher>`
- [RabbitMqMessagePublisher.cs](../../production/backend/src/Ticketing.Infrastructure/RabbitMq/RabbitMqMessagePublisher.cs) — `publisher confirmations`

### seq-04-het-han-giu-cho-tra-ton-kho

- [HoldExpiryWorker.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/HoldExpiryWorker.cs) — `RunSweepCycleAsync`
- [GaHoldExpiryWorker.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/GaHoldExpiryWorker.cs) — `RunSweepCycleAsync`
- [OrderExpiryWorker.cs](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Workers/OrderExpiryWorker.cs) — `RunCycleAsync`
- [InventoryReservationService.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs) — `ReleaseExpiredBatchAsync / ReleaseExpiredGaBatchAsync`
- [AvailabilityNotifier.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/AvailabilityNotifier.cs) — `NotifyAsync`
- [InventoryNotifyListener.cs](../../production/backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs) — `PublishNotificationAsync`
- [SignalRAvailabilityPublisher.cs](../../production/backend/src/Modules/Ticketing.Inventory/Realtime/SignalRAvailabilityPublisher.cs) — `PublishAsync`
- [EventDetailPage.tsx](../../production/frontend/src/catalog/EventDetailPage.tsx) — `createAvailabilityRealtime`
- [availabilityRealtime.ts](../../production/frontend/src/shared/realtime/availabilityRealtime.ts) — `AvailabilityBatch`
- [BookingQueries.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs) — `EffectiveStatus`
- [InventoryModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Inventory/InventoryModuleExtensions.cs) — `FanoutAvailabilityRealtimePublisher registration`

### seq-05-quet-qr-check-in

- [StaffScannerPage.tsx](../../production/frontend/src/scanner/StaffScannerPage.tsx) — `submitToken`
- [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `CheckInAsync`
- [CheckInService.cs](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs) — `ExecuteAsync`
- [CheckInAuthorizationService.cs](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInAuthorizationService.cs) — `AuthorizeAsync`
- [TicketQrVerifier.cs](../../production/backend/src/Ticketing.Core/Contracts/TicketQrVerifier.cs) — `Verify`

### seq-06-gui-duyet-va-duyet-su-kien

- [CreateEventPage.tsx](../../production/frontend/src/createEvent/CreateEventPage.tsx) — `handleSubmit`
- [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `SubmitEvent / ReviewEvent`
- [SubmitEventCommandHandler.cs](../../production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs) — `HandleAsync`
- [CatalogRepository.cs](../../production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/CatalogRepository.cs) — `CommitEventAsync`
- [ReviewEventCommand.cs](../../production/backend/src/Modules/Ticketing.Catalog/Application/Commands/ReviewEventCommand.cs) — `HandleAsync`
- [EventReviewPage.tsx](../../production/frontend/src/admin/catalog/EventReviewPage.tsx) — `EventReviewPage`
- [OutboxWorker.cs](../../production/backend/src/Ticketing.Api/OutboxWorker.cs) — `ExecuteAsync`
- [EventPublishedConsumer.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs) — `HandleAsync`
- [Event.cs](../../production/backend/src/Modules/Ticketing.Catalog/Domain/Entities/Event.cs) — `SubmitForReview / Approve / RejectReview`
- [appsettings.json](../../production/backend/src/Ticketing.Api/appsettings.json) — `Catalog.AutoApproveEvents`

### seq-07-hoan-tien

- [PaymentReviewPage.tsx](../../production/frontend/src/admin/finance/PaymentReviewPage.tsx) — `PaymentReviewPage`
- [OrdersPage.tsx](../../production/frontend/src/operations/OrdersPage.tsx) — `OrdersPage`
- [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `Refund`
- [IPaymentProvider.cs](../../production/backend/src/Modules/Ticketing.Payment/Contracts/IPaymentProvider.cs) — `CreateRefundAsync / QueryRefundAsync`
- [PaymentSettlementService.cs](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) — `ApplyVerifiedRefundAsync`
- [PaymentReconciliationWorker.cs](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/PaymentReconciliationWorker.cs) — `ReconcileRefundAsync`
- [OutboxWorker.cs](../../production/backend/src/Ticketing.Api/OutboxWorker.cs) — `ExecuteAsync`
- [RoutingOutboxPublisher.cs](../../production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs) — `PublishAsync`
- [PaymentRefundedConsumer.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/PaymentRefundedConsumer.cs) — `HandleAsync`
- [TicketRevoker.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketRevoker.cs) — `RevokeOrderCoreAsync`
- [BookingPaymentState.cs](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Services/BookingPaymentState.cs) — `TryMarkRefundPendingAsync / ApplyRefundAsync`

## Kiểm tra đầu ra

- **12/12** file parse XML thành công; `<diagram>` chứa `<mxGraphModel>` trực tiếp, không nén, mỗi file một page ngang.
- Không id trùng; mọi parent/source/target trỏ tới id tồn tại; sequence message đánh số liên tục và nối tới umlLifeline.
- Mọi shape nằm trong page/container theo tọa độ; ellipse không chồng nhau; kiểm tra các đoạn waypoint của association actor không xuyên bounding box ellipse khác.
- **48/48** use case có căn cứ gắn trong XML và bảng truy vết; các path code được liệt kê tồn tại tại thời điểm tạo tài liệu.
- Các phép kiểm tra tọa độ không xác nhận cách font, umlFrame, edge routing và nhãn thực tế được diagrams.net render. **Không có draw.io CLI; chưa export PNG, chưa kiểm tra bằng ảnh.** Không tạo ảnh thay thế bằng renderer khác để giả lập kết quả draw.io.
- Không sửa source hoặc chạy giao dịch, không chạy backend tests; tài liệu không chứng nhận runtime/deployment.

| Diagram | Vertex | Edge / message | XML và tham chiếu |
|---|---:|---:|---|
| `seq-01-dang-nhap-tao-phien` | 26 | 27 | Đạt |
| `seq-02-chon-ve-giu-cho-tao-don` | 29 | 28 | Đạt |
| `seq-03-thanh-toan-callback-phat-hanh-ve` | 43 | 40 | Đạt |
| `seq-04-het-han-giu-cho-tra-ton-kho` | 23 | 19 | Đạt |
| `seq-05-quet-qr-check-in` | 36 | 23 | Đạt |
| `seq-06-gui-duyet-va-duyet-su-kien` | 38 | 28 | Đạt |
| `seq-07-hoan-tien` | 47 | 26 | Đạt |
| `uc-00-tong-quan` | 22 | 13 | Đạt |
| `uc-01-mua-ve` | 19 | 13 | Đạt |
| `uc-02-quan-ly-su-kien` | 15 | 10 | Đạt |
| `uc-03-soat-ve` | 15 | 9 | Đạt |
| `uc-04-quan-tri-tai-chinh` | 15 | 11 | Đạt |

## Bổ sung class diagram

Đã thêm bộ class theo module tại [class/README.md](class/README.md). C# trích từ syntax tree Roslyn trên 535 file; frontend dùng TypeScript parser trên 226 file; Android đối chiếu MainActivity và hai anonymous client. Partial class `PaymentSettlementService` được gộp, không tạo hai lớp giả. Có 1.721 kiểu/module, 9.593 member/operation; đầy đủ chữ ký được khai báo trực tiếp, không suy diễn method body thành class.

Phạm vi function component được ghi là module React/TS; interface/type alias là contract, không phải entity. Quan hệ được phân giải từ kiểu/DI/base/import và 20 mapping EF FK đã đối chiếu source; FK mirror `OrderItemLink`/`TicketPrincipal` giữ nguyên. Các generic/member framework không được nhân bản thành node. Không bỏ chức năng chỉ vì không nằm trong 48 use case ban đầu: toàn bộ kiểu được trích trong production nằm trong TYPE-INDEX, kể cả Media, Notification, RBAC, cache, job và các trang quản trị.

[FUNCTION-MAP.md](class/FUNCTION-MAP.md) liên kết đủ 48 use case với lớp/module và page; [COVERAGE.md](class/COVERAGE.md) ghi manifest file, số lượng và giới hạn. Những đối chiếu này là kiểm tra cấu trúc source, không phải semantic compilation hay xác nhận runtime. Không có draw.io CLI; chưa render PNG.

## Use case đầy đủ — cập nhật phạm vi

Theo yêu cầu mở rộng, bộ hiện tại là [usecase/uc-full-he-thong.drawio](usecase/uc-full-he-thong.drawio), không còn giới hạn vào 48 use case của 5 sơ đồ tổng quát ban đầu. Có 284 use case chi tiết / 28 nhóm / 42 tab, 231 route đã ánh xạ và 41 worker/consumer đã phân loại. Mã UC trong bộ đầy đủ độc lập với mã UC ở các file ban đầu; dùng [TRACEABILITY mới](usecase/TRACEABILITY.md) để truy vết.

Các chức năng UI chưa hoàn tất, SMS mô phỏng, payout chỉ ghi nhận, API internal/development, feed/consumer legacy và điều kiện provider được ghi trong [COVERAGE mới](usecase/COVERAGE.md). Không bịa tính năng roadmap thành hiện trạng. Cấu trúc XML và đoạn waypoint đã kiểm tra độc lập; 4 quan hệ include/extend có đích hợp lệ và đoạn edge tường minh không xuyên ellipse không liên quan. Đây vẫn chưa phải kiểm tra ảnh render: không có draw.io CLI, chưa xuất PNG.

## Sequence ánh xạ 1:1 — cập nhật

Theo yêu cầu rà soát, đã có 284 sequence riêng cho 284 use case hiện tại tại [sequence/README.md](sequence/README.md). Bảy file tổng hợp trước đó chỉ là ngữ cảnh, không được tính là đã bao phủ 284 UC. [UC-SEQUENCE-MAP.csv](sequence/UC-SEQUENCE-MAP.csv) và thuộc tính XML liên kết hai chiều; bảng use case có cột Sequence tương ứng.

Nội dung được dựng từ entry point và lời gọi/guard/state trong source, có phân giải DI/retry/callback theo khai báo; các phần gộp và giả định PostgreSQL ghi trong TRACEABILITY/AUDIT của bộ sequence. Không thêm API/DB vào UI-only, không bịa endpoint riêng cho include, không thay worker bằng request UI. Chưa export PNG/visual QA của bộ mới; PNG của 7 sơ đồ tổng hợp được giữ nguyên.

## Cập nhật export PNG cho 284 sequence — 27/10/2026

Đã dùng CLI draw.io do người dùng cung cấp tại `F:/Apps/draw.io/draw.io.exe` để xuất đủ **284/284 PNG** cạnh file nguồn trong `sequence/by-usecase/`. Cập nhật này thay thế các ghi chú chưa có PNG của bộ sequence mới ở trên. PNG của bộ class/use case không thuộc đợt xuất này. Mục lục sequence có liên kết từng ảnh; manifest lưu kích thước, dung lượng và SHA-256. Kiểm tra toàn bộ cấu trúc file ảnh và xem mẫu render; chưa rà trực quan mọi ảnh.
