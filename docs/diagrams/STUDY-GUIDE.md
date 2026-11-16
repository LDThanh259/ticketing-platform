# Các use case và sequence nên đọc sâu

Chọn **13 cặp chính** trong 284 cặp hiện có, theo vòng đời một giao dịch bán vé và các rủi ro mất tiền, bán trùng, phát hành trùng hoặc dùng vé sai quyền. Thứ tự dưới đây là thứ tự học đề xuất; worker hết hạn là nhánh cạnh luồng mua, outbox là cơ chế dùng xuyên suốt.

**PayPal là provider thanh toán chính theo xác nhận của bạn.** Bộ chính ưu tiên checkout, capture, webhook và refund PayPal; VNPAY chỉ để đọc bổ sung.

Đây là **kế hoạch đọc và kiểm chứng**, không phải kết quả chạy thử. Các tình huống bên dưới là câu hỏi cần đối chiếu với code, cấu hình và dữ liệu thực tế; không mặc định mọi ca đã được hệ thống xử lý đúng.

Mở [bộ use case](usecase/uc-full-he-thong.drawio), tìm ellipse theo mã UC; mỗi hàng dưới đây dẫn tới đúng sequence và PNG của use case đó. Căn cứ từng lời gọi, quyết định phân giải DI và phần code đã gộp nằm trong [TRACEABILITY](sequence/TRACEABILITY.md).

## Bộ chính: 13 cặp

| Thứ tự | Use case | Sequence / ảnh | API bắt đầu / trigger | Trọng tâm |
|---:|---|---|---|---|
| 1 | **UC01-08 — Đăng nhập qua OpenIddict và tạo phiên BFF** | [drawio](sequence/by-usecase/seq-UC01-08.drawio) · [PNG](sequence/by-usecase/seq-UC01-08.png) | `GET /auth/login` · [source](../../production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L23) | Hiểu actor, phiên đăng nhập và ranh giới tin cậy trước khi đọc nghiệp vụ. |
| 2 | **UC11-01 — Giữ chỗ ghế / vé GA** | [drawio](sequence/by-usecase/seq-UC11-01.drawio) · [PNG](sequence/by-usecase/seq-UC11-01.png) | `POST /api/booking/holds` · [source](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L44) | Cạnh tranh tồn kho, giao dịch và idempotency. |
| 3 | **UC26-01 — Trả ghế được giữ quá hạn** | [drawio](sequence/by-usecase/seq-UC26-01.drawio) · [PNG](sequence/by-usecase/seq-UC26-01.png) | Không có HTTP API · timer/startup → `HoldExpiryWorker.RunSweepCycleAsync` · [source](../../production/backend/src/Modules/Ticketing.Inventory/Application/HoldExpiryWorker.cs#L55) | Thời hạn giữ chỗ và tranh chấp với bước mua/thanh toán. |
| 4 | **UC11-03 — Xem báo giá, phí và tổng tiền máy chủ** | [drawio](sequence/by-usecase/seq-UC11-03.drawio) · [PNG](sequence/by-usecase/seq-UC11-03.png) | `GET /api/booking/holds/{id}/quote` · [source](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L46) | Ai quyết định giá, phí và cách làm tròn. |
| 5 | **UC11-05 — Tạo đơn mua vé từ giữ chỗ** | [drawio](sequence/by-usecase/seq-UC11-05.drawio) · [PNG](sequence/by-usecase/seq-UC11-05.png) | `POST /api/booking/orders` · [source](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L48) | Chuyển từ hold sang order, quyền sở hữu và trạng thái ban đầu. |
| 6 | **UC12-03 — Tạo checkout PayPal** | [drawio](sequence/by-usecase/seq-UC12-03.drawio) · [PNG](sequence/by-usecase/seq-UC12-03.png) | `POST /api/payments/paypal/attempts` · [source](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs#L48) | Quyền sở hữu order, payment attempt và PayPal order ID. |
| 7 | **UC12-04 — Yêu cầu capture giao dịch PayPal** | [drawio](sequence/by-usecase/seq-UC12-04.drawio) · [PNG](sequence/by-usecase/seq-UC12-04.png) | `POST /api/payments/paypal/capture` · [source](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs#L49) | Phân biệt người mua approve với capture và trạng thái đã xác minh. |
| 8 | **UC12-05 — Tiếp nhận và xác minh webhook PayPal** | [drawio](sequence/by-usecase/seq-UC12-05.drawio) · [PNG](sequence/by-usecase/seq-UC12-05.png) | `POST /api/payments/webhooks/paypal` · [source](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs#L50) | Xác minh webhook, settlement và xử lý trùng/đến muộn. |
| 9 | **UC26-10 — Phát hành vé sau khi xác minh thanh toán** | [drawio](sequence/by-usecase/seq-UC26-10.drawio) · [PNG](sequence/by-usecase/seq-UC26-10.png) | Không có HTTP API · RabbitMQ delivery → `PaymentConfirmedRabbitMqWorker.HandleDeliveryAsync` · [source](../../production/backend/src/Modules/Ticketing.Ticketing/Workers/PaymentConfirmedRabbitMqWorker.cs#L192) | Tính nhất quán bất đồng bộ giữa thanh toán và vé. |
| 10 | **UC15-01 — Quét QR và ghi nhận check-in trực tuyến** | [drawio](sequence/by-usecase/seq-UC15-01.drawio) · [PNG](sequence/by-usecase/seq-UC15-01.png) | `POST /api/admission/check-ins` · [source](../../production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs#L40) | Chữ ký QR, trạng thái vé, quyền nhân viên và chống dùng lại. |
| 11 | **UC18-04 — Yêu cầu hoàn toàn bộ giao dịch** | [drawio](sequence/by-usecase/seq-UC18-04.drawio) · [PNG](sequence/by-usecase/seq-UC18-04.png) | `POST /api/admin/payments/{id}/refunds` · [source](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs#L68) | Phân quyền nhạy cảm và sự khác nhau giữa yêu cầu hoàn tiền với xác nhận hoàn tiền. |
| 12 | **UC26-12 — Thu hồi vé sau hoàn tiền đã được xác minh** | [drawio](sequence/by-usecase/seq-UC26-12.drawio) · [PNG](sequence/by-usecase/seq-UC26-12.png) | Không có HTTP API · sự kiện `payment.refunded` → `PaymentRefundedConsumer.HandleAsync` · [source](../../production/backend/src/Modules/Ticketing.Ticketing/Application/PaymentRefundedConsumer.cs#L52) | Kết nối refund với hiệu lực sử dụng vé. |
| 13 | **UC26-23 — Giao sự kiện outbox và retry theo chính sách** | [drawio](sequence/by-usecase/seq-UC26-23.drawio) · [PNG](sequence/by-usecase/seq-UC26-23.png) | Không có HTTP API · vòng polling → `OutboxWorker.RunOnceAsync` · [source](../../production/backend/src/Ticketing.Api/OutboxWorker.cs#L62) | Cơ chế chuyển sự kiện sau transaction và phục hồi khi lỗi. |

### Cách dùng đường dẫn API

Các đường dẫn trong bảng là **route tương đối của backend**: URL gọi thực tế là `{BASE_URL}` cộng với route, tùy môi trường đang chạy; chưa giả định host hoặc port. `{id}` ở báo giá là **hold ID**, còn `{id}` ở refund là **payment attempt ID**. Giữ đúng HTTP method, thông tin xác thực, payload và header cần thiết theo source.

UC01-08 bắt đầu tại `GET /auth/login`, chuyển qua `GET /connect/authorize` rồi quay lại `GET /auth/callback`. `POST /api/payments/webhooks/paypal` là đầu nhận callback từ PayPal. Các hàng worker/consumer chỉ có trigger nền, không có endpoint riêng để gọi như API. API ở bảng là entry của sequence; hình có thể đặt UI hoặc provider trước entry đó.

Mỗi liên kết **PNG** mở ảnh tương ứng; **drawio** mở file chỉnh sửa được. Danh sách này vẫn ưu tiên PayPal là provider chính.

## Câu hỏi và tình huống kiểm chứng theo từng cặp

### 1. UC01-08 — Phiên đăng nhập

- Đọc `AuthController`, `PostgresSessionStore` và `PostgresUserProvisioningService` qua TRACEABILITY. Xác định phần do ứng dụng xử lý và phần do OpenIddict/framework thực hiện.
- Kiểm tra callback hợp lệ, callback bị sửa và return URL ngoài danh sách cho phép; quan sát có tạo phiên hay chuyển hướng sai hay không.
- Gọi API nghiệp vụ bằng phiên hợp lệ, phiên hết hạn và phiên của người dùng khác. Ghi lại ranh giới giữa xác thực phiên với kiểm tra quyền của từng nghiệp vụ.

### 2. UC11-01 — Giữ chỗ

- Theo `CreateHoldHandler → InventoryReservationService` và transaction thực tế. Xác định dữ liệu được khóa/cập nhật ở đâu, trạng thái `HoldStatus.Active` được ghi khi nào.
- Cho hai người đồng thời giữ cùng ghế; với GA, gửi tổng số lượng vượt phần còn lại. Đối chiếu kết quả API với số ghế/sức chứa trong DB.
- Gửi lại cùng `Idempotency-Key` với cùng payload, rồi với payload khác; kiểm tra phạm vi key và khả năng tạo hold trùng.

### 3. UC26-01 — Hold hết hạn

- Xác định worker được đăng ký/bật ở cấu hình nào, cách lấy thời gian và điều kiện chọn ghế cần trả.
- Kiểm tra ngay trước, tại và sau hạn; chạy worker lặp lại. Quan sát tồn kho có bị trả nhiều lần hay không.
- Cho worker chạy đồng thời với tạo đơn hoặc xử lý thanh toán. Đây là tình huống cần xác minh bằng dữ liệu và test đồng thời, không chỉ nhìn thứ tự mũi tên.
- Nhánh GA có use case riêng **UC26-02**; UC26-01 không đại diện cho toàn bộ logic trả sức chứa GA.

### 4. UC11-03 — Báo giá

- Theo các reader giá/hạng vé, sơ đồ và chính sách phí. Ghi lại nguồn của giá gốc, phí và tổng tiền cuối.
- Thử sửa giá/tổng tiền phía client; so sánh báo giá với dữ liệu ghi trên order và payment attempt.
- Kiểm tra nhiều hạng vé, số lượng, làm tròn và thay đổi cấu hình giá giữa lúc xem báo giá với lúc tạo đơn. Xác định hệ thống chốt giá tại bước nào.

### 5. UC11-05 — Tạo đơn

- Theo `CreateOrderHandler`, transaction xuyên module và chỗ ghi `OrderStatus.PendingPayment`.
- Thử hold còn hạn, hết hạn, đã dùng và hold thuộc người khác. Đối chiếu quyền sở hữu ở backend.
- Gửi lặp cùng yêu cầu/key; kiểm tra có tạo nhiều order hoặc trừ/chiếm tồn kho thêm không. So sánh tổng tiền order với quy tắc báo giá.

### 6. UC12-03 — Checkout PayPal

- Theo `IBookingPaymentState → BookingPaymentState` và `IPaymentProvider → PayPalAdapter`. Xác định liên kết giữa order nội bộ, payment attempt và PayPal order ID.
- Kiểm tra đơn hợp lệ, hết hạn, đã thanh toán và đơn thuộc người khác. Xác định nguồn số tiền/currency gửi tới PayPal và cách lưu reference.
- Lặp yêu cầu cùng idempotency key; thử timeout sau khi PayPal tạo order nhưng trước khi ứng dụng nhận/lưu phản hồi. Quan sát có tạo nhiều attempt hoặc PayPal order hay không.

### 7. UC12-04 — Capture PayPal

- Theo `PaymentEndpoints.CapturePayPalPayment → PayPalAdapter`; xác định phần nào chỉ gửi yêu cầu capture, phần nào kiểm chứng kết quả và cập nhật trạng thái nội bộ.
- Thử chưa approve, đã approve, capture lặp, PayPal order ID thuộc giao dịch khác, provider timeout hoặc phản hồi pending/lỗi.
- Cho capture và webhook tới gần đồng thời. Đối chiếu dữ liệu để phân biệt **approve**, **capture** và **settlement**, không suy ra ba bước là một hoặc đều đã thành công từ trang return.

### 8. UC12-05 — Webhook PayPal và settlement

- Theo bước xác minh webhook trong `PayPalAdapter`, rồi `RetryingPaymentSettlementService → PostgresTransactionRetry → PaymentSettlementService`. Xác định transaction bao quanh payment, order, tồn kho và outbox.
- Kiểm tra xác minh thất bại, reference không khớp, số tiền/currency lệch và sự kiện không thuộc loại cần xử lý. Đối chiếu các guard thực trong source trước khi đặt kỳ vọng.
- Gửi lại cùng webhook, thay đổi thứ tự giao sự kiện và cho webhook tới trước/sau phản hồi capture. Kiểm tra khả năng settlement hoặc phát sự kiện nhiều lần.
- Thử tiền đến sau khi hold/order hết hạn, webhook thất lạc và provider chưa xác nhận dứt điểm. Xác định điều kiện xử lý ngoại lệ, đối soát hoặc yêu cầu xem xét thủ công.

### 9. UC26-10 — Phát hành vé

- Theo queue/consumer đến `TicketIssuer`, inbox/outbox và điểm ACK. Đối chiếu điều kiện order đã trả tiền với lúc ghi `TicketStatus.Issued`.
- Giao lại cùng message, dừng worker giữa transaction và ACK, rồi khởi động lại. Kiểm tra số lượng vé và quan hệ vé–ghế, không chỉ kết quả ACK.
- Thử order chưa trả tiền hoặc đã hoàn tiền. Khi tiền đã nhận nhưng vé chưa đủ, đọc thêm **UC26-11** về phục hồi phát hành.

### 10. UC15-01 — Check-in

- Theo `AdmissionEndpoints → CheckInService`, `ITicketStateGuard`, bộ kiểm chữ ký và kho idempotency. Xác định nơi kiểm tra suất/cổng/phân công.
- Kiểm tra QR hợp lệ, bị sửa, vé đã thu hồi, sai suất/cổng và nhân viên không được phân công.
- Quét cùng vé đồng thời trên hai thiết bị; tách trường hợp retry cùng key với lần quét mới bằng key khác. Quan sát bản ghi check-in và kết quả trả về từng máy.

### 11. UC18-04 — Refund

- Xác nhận MFA, permission, điều kiện payout đã confirmed, vé đã sử dụng và quyền override; tìm audit tương ứng.
- Thử yêu cầu trùng, provider lỗi hoặc chưa xác nhận, và sự cố sau khi provider nhận yêu cầu nhưng trước khi ứng dụng lưu kết quả.
- Phân biệt yêu cầu refund được tiếp nhận với refund đã được xác minh. Theo dõi thời điểm thay đổi payment/order và phát sự kiện thu hồi.
- Ưu tiên nhánh `PayPalAdapter` và PayPal sandbox theo provider chính. Kiểm chứng reference của giao dịch hoàn tiền và thời điểm provider xác nhận; nếu đọc nhánh VNPAY bổ sung, không suy ra nó hỗ trợ API refund tương đương.

### 12. UC26-12 — Thu hồi vé

- Theo `PaymentRefundedConsumer → TicketRevoker`, khóa order, inbox và trạng thái vé `Revoked`.
- Giao lại sự kiện refund và kiểm tra tính lặp an toàn; thử quét vé sau khi consumer đã commit.
- Đo khoảng trễ từ xác nhận refund đến thu hồi. Kiểm tra tranh chấp giữa check-in với thu hồi và cách hệ thống xử lý vé đã dùng.

### 13. UC26-23 — Outbox và retry

- Theo `OutboxWorker` và `PostgresOutboxRepository`; xác định enqueue, nhận việc, publish, đánh dấu đã giao và chính sách retry.
- Cho broker/provider không sẵn sàng, dừng worker sau publish nhưng trước khi ghi đã giao, rồi chạy lại. Quan sát sự kiện bị giao lại và cách consumer xử lý trùng.
- Kiểm chứng dữ liệu nghiệp vụ và outbox có thực sự cùng transaction ở từng producer. Không mặc định mọi producer đều có cùng bảo đảm chỉ vì dùng chung worker.

## Đọc tiếp sau bộ chính

Mỗi mục vẫn là một cặp UC–sequence riêng, không gộp vào sơ đồ của bộ chính.

| Use case | Lý do đọc tiếp | Sequence |
|---|---|---|
| **UC08-08 — Duyệt hoặc từ chối sự kiện** | Hiểu vòng đời catalog, phạm vi tổ chức và điều kiện cho phép bán. Đọc UC08-07 làm ngữ cảnh trước đó. | [drawio](sequence/by-usecase/seq-UC08-08.drawio) |
| **UC26-02 — Trả sức chứa GA được giữ quá hạn** | Bổ sung nhánh tồn kho không đánh số ghế. | [drawio](sequence/by-usecase/seq-UC26-02.drawio) |
| **UC12-01 — Tạo yêu cầu thanh toán VNPAY** | Provider bổ sung; so sánh khởi tạo giao dịch với PayPal checkout. | [drawio](sequence/by-usecase/seq-UC12-01.drawio) |
| **UC12-02 — Tiếp nhận và xác minh IPN VNPAY** | Provider bổ sung; so sánh xác minh IPN với webhook PayPal. | [drawio](sequence/by-usecase/seq-UC12-02.drawio) |
| **UC26-11 — Khôi phục phát hành vé còn thiếu của đơn đã trả tiền** | Kiểm chứng khả năng phục hồi sau sự cố. | [drawio](sequence/by-usecase/seq-UC26-11.drawio) |
| **UC13-02 — Xem mã QR của vé thuộc sở hữu** | Kiểm tra quyền sở hữu và nguồn dữ liệu QR trước lúc check-in. | [drawio](sequence/by-usecase/seq-UC13-02.drawio) |
| **UC15-05 — Đồng bộ các lượt soát vé ngoại tuyến** | Kiểm tra xung đột offline/online; đọc thêm UC15-03/04/09 để hiểu bundle và thao tác cục bộ. | [drawio](sequence/by-usecase/seq-UC15-05.drawio) |
| **UC26-07 — Đối soát thanh toán / hoàn tiền đang chờ xác minh** | Hiểu phục hồi khi callback bị mất hoặc trạng thái provider chưa rõ. | [drawio](sequence/by-usecase/seq-UC26-07.drawio) |
| **UC28-01 — Gửi email vé QR sau khi phát hành đủ vé** | Tách trạng thái phát hành vé khỏi kết quả giao thông báo. | [drawio](sequence/by-usecase/seq-UC28-01.drawio) |

## Cách ghi nhận kết quả kiểm chứng

Với mỗi cặp, ghi lại **actor/quyền → đầu vào và key → trạng thái trước → request hoặc message → trạng thái sau → sự kiện/side effect → phản hồi**. Đối chiếu cả ba: nhãn use case, mũi tên/nhánh trong sequence và method thực trong source. Ghi riêng lỗi diagram, lỗi implementation và khác biệt do cấu hình.

Làm từng vòng nhỏ: đọc source và một luồng thành công trước, sau đó lỗi đầu vào/quyền, rồi retry và chạy đồng thời. Dùng môi trường thử nghiệm và sandbox của cổng thanh toán cho các ca tiền; mục tiêu là kiểm tra hành vi chứ không tạo giao dịch thật.

Các PNG dài đã bị giới hạn chiều cao 3.000 pixel do lỗi render khổ lớn; nên mở `.drawio` để đọc chữ và điều kiện chi tiết. Các phần được gộp trong sequence phải được mở lại từ TRACEABILITY khi kiểm chứng, đặc biệt refund và callback provider. Sơ đồ là mô hình tĩnh, không thay cho quan sát runtime.
