# UML nền tảng bán vé sự kiện

Bộ tài liệu mô tả source tại working tree ngày **27/10/2026**, HEAD **26abe76**. Gồm bộ **class diagram đầy đủ theo module**, **bộ use case đầy đủ nhiều tab** và **bộ 284 sequence riêng theo UC** (kèm 5 use case và 7 sequence tổng hợp ban đầu), XML `<mxfile>` không nén. Mỗi file sequence chứa một diagram; bộ use case đầy đủ và class theo module chứa nhiều page. Không thay đổi source ứng dụng.

## Sequence đầy đủ — mỗi use case một sequence

**[Lộ trình đọc sâu và kiểm chứng: 13 cặp cốt lõi — PayPal là provider chính](STUDY-GUIDE.md)** — thứ tự học, điểm cần đọc trong source và tình huống kiểm tra cho từng cặp.

**[Mở mục lục 284 sequence](sequence/README.md)**. Bộ chuẩn tại `sequence/by-usecase/` có đúng **284 use case ↔ 284 sequence riêng**, không còn dùng 7 sơ đồ tổng hợp để thay thế cho toàn bộ use case.

- [Bảng đối chiếu UC ↔ Sequence](sequence/UC-SEQUENCE-MAP.csv)
- [Kết quả rà thiếu và kiểm tra nội dung](sequence/AUDIT.md)
- [Truy vết source của từng sequence](sequence/TRACEABILITY.md)

Bảy sequence tổng hợp và PNG hiện có được giữ để tham khảo. Bộ 284 sequence mới đã có đủ PNG cùng tên trong `sequence/by-usecase/`; [mục lục](sequence/README.md) có liên kết ảnh từng use case. Đã kiểm tra XML, tham chiếu, thứ tự message, độ bao phủ và tính hợp lệ của toàn bộ PNG; đã xem mẫu render.

## Use case đầy đủ — bản hiện tại

**Mở [uc-full-he-thong.drawio](usecase/uc-full-he-thong.drawio)**: 284 use case chi tiết, 28 nhóm chức năng, 42 tab/page trong một file. Bộ mới bao phủ 231/231 route riêng biệt đã kiểm kê và phân loại 41 worker/consumer, kèm các chức năng UI/Android có căn cứ.

- [Mục lục use case theo nhóm](usecase/README.md)
- [Từng chức năng → endpoint/UI/handler](usecase/TRACEABILITY.md)
- [Đối chiếu phạm vi, placeholder và giới hạn](usecase/COVERAGE.md)

Trang đầu là tổng quan, các tab sau chia theo nhóm để đọc và chỉnh sửa. Các nhóm nội bộ/mô phỏng, xử lý nền và chức năng phụ thuộc cấu hình được ghi riêng. **Năm file use case ban đầu là bản tổng quát cũ, không phải bộ đầy đủ**; giữ lại để tham khảo. Sequence và class hiện có vẫn nằm ở các mục phía dưới.

## Sơ đồ class — phần bổ sung theo yêu cầu

Ưu tiên đọc [tổng quan lớp nghiệp vụ](class/class-00-tong-quan-nghiep-vu.drawio), rồi [mục lục class theo chức năng/module](class/README.md). Bản chi tiết gồm **1.721 kiểu/module** (1.080 kiểu C#, 638 kiểu/module TypeScript, 3 lớp Java), **9.593 member/operation** và **2.639 quan hệ có căn cứ**. Bao phủ Domain, API, Application, Infrastructure/DbContext, DTO/contract, frontend và Android; các thành phần sinh tự động/test/migration được ghi rõ ngoài phạm vi.

- [Chức năng → lớp và trang](class/FUNCTION-MAP.md)
- [Chỉ mục tìm lớp](class/TYPE-INDEX.csv)
- [Kiểm tra độ bao phủ và giới hạn](class/COVERAGE.md)

Tổng quan chỉ hiện tên lớp để định hướng; thuộc tính và phương thức đầy đủ ở các tab trong file module. Bộ class dùng nhiều page vì giữ toàn bộ signature, không cắt bằng dấu ba chấm. Phần class chưa được export PNG trong đợt xuất sequence này.

## Mở và chỉnh sửa

Mở diagrams.net hoặc draw.io Desktop → **File → Open From → Device** → chọn file `.drawio`. Dùng **View → Zoom → Fit Page** để xem tổng thể, sau đó zoom để đọc message. Các shape, nhãn và connector đều chỉnh sửa được. File dùng trang ngang tùy chỉnh: use case 1600 × 1100; sequence 3600 × 2400 đơn vị canvas, ưu tiên đọc trên màn hình. Khi in có thể chọn Fit to one landscape page; sequence nhiều lifeline cần khổ giấy lớn để đọc rõ.

Bộ 284 sequence hiện có PNG xuất bằng `F:/Apps/draw.io/draw.io.exe`, lưu cạnh `.drawio` trong `sequence/by-usecase/`. Các PNG tổng hợp cũ được giữ nguyên. Có thể xuất lại bằng [export-png.ps1](sequence/export-png.ps1).

## Mục lục bộ ban đầu và căn cứ chính

Các liên kết code dưới đây trỏ tới source thực, không dùng tài liệu kế hoạch làm bằng chứng implementation. Bảng truy vết từng use case và danh sách căn cứ đầy đủ cho từng sequence nằm trong [NOTES.md](NOTES.md).

| Diagram | Mô tả | File nguồn | Code / endpoint chính làm căn cứ |
|---|---|---|---|
| `uc-00-tong-quan` | Phạm vi nghiệp vụ và actor | [Mở .drawio](usecase/uc-00-tong-quan.drawio) | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `GetPublicEvents / SubmitEvent / ReviewEvent`<br>[BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `/api/booking`<br>[PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `/api/payments`<br>[AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `/api/admission` |
| `uc-01-mua-ve` | Phạm vi nghiệp vụ và actor | [Mở .drawio](usecase/uc-01-mua-ve.drawio) | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `GET /api/catalog/events; GET /api/catalog/events/{id}`<br>[EventDetailPage.tsx](../../production/frontend/src/catalog/EventDetailPage.tsx) — `EventDetailPage / startCheckout`<br>[BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `POST /api/booking/holds` |
| `uc-02-quan-ly-su-kien` | Phạm vi nghiệp vụ và actor | [Mở .drawio](usecase/uc-02-quan-ly-su-kien.drawio) | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `POST /api/catalog/events; PUT /api/catalog/events/{id}`<br>[ShowsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs) — `CreateShow / CancelShow / AssignMapVersion`<br>[TicketTypesController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs) — `CreateTicketType / UpdateTicketType / CloseTicketType` |
| `uc-03-soat-ve` | Phạm vi nghiệp vụ và actor | [Mở .drawio](usecase/uc-03-soat-ve.drawio) | [AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `GET /api/admission/my-check-in-scopes`<br>[AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `POST /api/admission/check-ins`<br>[StaffScannerPage.tsx](../../production/frontend/src/scanner/StaffScannerPage.tsx) — `submitToken` |
| `uc-04-quan-tri-tai-chinh` | Phạm vi nghiệp vụ và actor | [Mở .drawio](usecase/uc-04-quan-tri-tai-chinh.drawio) | [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `POST /api/catalog/events/{id}/review`<br>[AdminUsersController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs) — `/api/v1/identity/users: List / Update / Lock / Ban / RevokeSessions`<br>[AdminRolesController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs) — `/api/v1/identity: roles / permissions / user roles` |
| `seq-01-dang-nhap-tao-phien` | Credentials/MFA trước OIDC, PKCE và session lưu PostgreSQL | [Mở .drawio](sequence/seq-01-dang-nhap-tao-phien.drawio) | [AuthLoginPanel.tsx](../../production/frontend/src/auth/AuthLoginPanel.tsx) — `handleCredentials / handleMfa`<br>[AccountController.cs](../../production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs) — `Login / VerifyLoginMfa / SignInAccountAsync`<br>[AccountService.cs](../../production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs) — `LoginAsync / VerifyLoginMfaAsync` |
| `seq-02-chon-ve-giu-cho-tao-don` | Giữ vé có idempotency, tranh chấp tồn kho và checkout theo giá máy chủ | [Mở .drawio](sequence/seq-02-chon-ve-giu-cho-tao-don.drawio) | [EventDetailPage.tsx](../../production/frontend/src/catalog/EventDetailPage.tsx) — `startCheckout`<br>[CheckoutPage.tsx](../../production/frontend/src/checkout/CheckoutPage.tsx) — `CheckoutPage`<br>[BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) — `MapBookingPublicEndpoints` |
| `seq-03-thanh-toan-callback-phat-hanh-ve` | VNPAY IPN / PayPal webhook, settlement idempotent, queue phát hành vé và email QR | [Mở .drawio](sequence/seq-03-thanh-toan-callback-phat-hanh-ve.drawio) | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `VnpayIpn / PayPalWebhook`<br>[PaymentSettlementService.cs](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) — `ApplyVerifiedPaymentSuccessAsync`<br>[TicketIssuer.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs) — `IssueCoreAsync`<br>[BookingNotificationConsumer.cs](../../production/backend/src/Modules/Ticketing.Notification/Application/BookingNotificationConsumer.cs) — `BookingSucceededNotificationConsumer` |
| `seq-04-het-han-giu-cho-tra-ton-kho` | Worker riêng cho ghế, GA và đơn; PostgreSQL NOTIFY chuyển tiếp SignalR | [Mở .drawio](sequence/seq-04-het-han-giu-cho-tra-ton-kho.drawio) | [HoldExpiryWorker.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/HoldExpiryWorker.cs) — `RunSweepCycleAsync`<br>[GaHoldExpiryWorker.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/GaHoldExpiryWorker.cs) — `RunSweepCycleAsync`<br>[OrderExpiryWorker.cs](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Workers/OrderExpiryWorker.cs) — `RunCycleAsync` |
| `seq-05-quet-qr-check-in` | Assignment/cổng, idempotency, chữ ký QR, sai suất và vé đã sử dụng | [Mở .drawio](sequence/seq-05-quet-qr-check-in.drawio) | [StaffScannerPage.tsx](../../production/frontend/src/scanner/StaffScannerPage.tsx) — `submitToken`<br>[AdmissionEndpoints.cs](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs) — `CheckInAsync`<br>[CheckInService.cs](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs) — `ExecuteAsync` |
| `seq-06-gui-duyet-va-duyet-su-kien` | Hai chế độ duyệt, scope/MFA, optimistic guard và provision tồn kho sau publish | [Mở .drawio](sequence/seq-06-gui-duyet-va-duyet-su-kien.drawio) | [CreateEventPage.tsx](../../production/frontend/src/createEvent/CreateEventPage.tsx) — `handleSubmit`<br>[EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) — `SubmitEvent / ReviewEvent`<br>[SubmitEventCommandHandler.cs](../../production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs) — `HandleAsync` |
| `seq-07-hoan-tien` | Refund idempotent, bảo vệ payout/vé đã dùng, reconciliation và thu hồi vé theo payment.refunded | [Mở .drawio](sequence/seq-07-hoan-tien.drawio) | [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) — `Refund`<br>[PaymentSettlementService.cs](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) — `ApplyVerifiedRefundAsync`<br>[TicketRevoker.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketRevoker.cs) — `RevokeOrderCoreAsync` |

## Quy ước ký hiệu

- Actor `umlActor` nằm ngoài container hệ thống; use case là ellipse. Tên nghiệp vụ dùng động từ + đối tượng; mã `UCxx-yy` ổn định để truy vết.
- Đường liên kết actor–use case không có mũi tên, chỉ thể hiện sự tham gia. Actor Email/PayPal/VNPAY cũng có thể nhận lời gọi; vị trí bên ngoài không ngụ ý họ luôn khởi tạo use case.
- `«include»` từ soát vé tới kiểm tra QR biểu diễn bước bắt buộc của lần quét online mới, sau khi qua quyền/idempotency. Các quan hệ thứ tự, tiền điều kiện và xử lý nền được mô tả ở sequence, không tự gắn `include/extend`.
- Sequence dùng `umlLifeline`; mũi tên đặc là lời gọi đồng bộ, mũi tên mở là thông điệp bất đồng bộ, nét đứt là trả về. Message đánh số liên tục trong từng file.
- `alt`: các nhánh loại trừ; `opt`: chỉ chạy khi điều kiện đúng; `loop`: lặp theo guard. Nhánh trả lỗi kết thúc request. Các đoạn request mới hoặc xử lý nền có chú thích điều kiện tiếp tục; không có ngụ ý thao tác sau chạy cả khi nhánh trước thất bại.
- Một số lifeline là **nhóm thành phần được ghi tên tường minh**, ví dụ `OutboxWorker / RoutingOutboxPublisher`, hoặc hai trang UI tham gia các thời điểm khác nhau. Đây là cách gộp để vừa một trang, không phải tên lớp mới. Cột PostgreSQL gộp các DbContext/raw SQL của cùng database; không suy diễn mỗi module có database vật lý riêng.
- Tên lớp, method, endpoint, enum, event và queue giữ tiếng Anh theo code. Hover các use case/lifeline có căn cứ để xem thuộc tính `tooltip`; XML cũng có `evidence` dạng path + symbol/route.
- Không tự thêm Repository: Catalog có `CatalogRepository` thật; Booking, Admission và Payment thể hiện DbContext/raw SQL qua service/handler và UoW.

## Phạm vi kiểm chứng

Đã kiểm tra XML, mỗi file một page ngang, id duy nhất, parent/source/target hợp lệ, đánh số message, căn cứ file tồn tại, shape nằm trong trang/container, ellipse không chồng nhau và đường actor không đi xuyên use case khác theo tọa độ XML. Đây là kiểm tra cấu trúc/tọa độ, **không thay thế render bằng draw.io**. Chi tiết kết quả trong [NOTES.md](NOTES.md#kiểm-tra-đầu-ra).

Không chạy backend/frontend tests vì chỉ thêm tài liệu; không xác nhận deployment, credential, email thật hoặc giao dịch thanh toán thật.
