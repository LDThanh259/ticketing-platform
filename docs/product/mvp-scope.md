# Phạm vi MVP nền tảng bán vé sự kiện

**Trạng thái:** Partially approved — còn hai quyết định mở  
**Chủ sở hữu:** Product Owner  
**Đối tượng đọc:** Product, Engineering, Design, QA, Operations  
**Cập nhật:** 2026-10-21 (bổ sung ưu tiên payment; baseline sản phẩm từ 13/08)

## Cập nhật ưu tiên payment ngày 21/10/2026

**Ưu tiên xử lý PayPal vì owner xác nhận đã có đủ môi trường sandbox để test. VNPAY tạm ngưng các bước tích hợp/acceptance cần provider do chưa có sandbox.** Thông tin sẵn sàng môi trường do owner cung cấp, chưa thay bằng chứng test thực tế.

Luồng PayPal sandbox được phép tiếp tục sửa/test ngay, không bị chặn bởi câu hỏi provider production. Chỉ dùng currency PayPal hỗ trợ và giao dịch sandbox; không tự quy đổi VND, không dùng live thay sandbox. Các bước VNPAY chưa chạy phải ghi `DEFERRED — thiếu sandbox`; mở lại khi owner cấp sandbox và môi trường được xác minh. Static/unit tests VNPAY hiện có vẫn được duy trì.

Các dòng VNPAY/VND bên dưới là baseline sản phẩm đã ghi trước đây, không còn là thứ tự ưu tiên triển khai/kiểm thử hiện tại. Chưa có quyết định đổi provider/currency production hoặc go-live từ cập nhật này. Xem [chỉ thị và quyết định](decision-backlog.md#ưu-tiên-thực-hiện-payment--chỉ-thị-ngày-21102026), [kế hoạch](../reviews/2026-10-21-remediation-plan.md) và [prompt xác minh](../reviews/2026-10-21-verification-prompts.md).

## 1. Mục tiêu

MVP chứng minh một luồng bán vé khép kín, an toàn về inventory và có thể vận hành cho sự kiện thật ở quy mô ban đầu:

1. Organizer tạo và phát hành một sự kiện có một hoặc nhiều suất diễn.
2. Organizer định nghĩa hạng vé/zone bằng Map Editor hoặc cấu hình vé không đánh số.
3. Customer khám phá sự kiện, chọn vé, giữ chỗ, thanh toán và nhận vé điện tử.
4. Staff xác minh và check-in vé tại cổng.
5. Organizer theo dõi doanh số, đơn hàng và trạng thái check-in cơ bản.

MVP không nhằm tái tạo toàn bộ Ticketbox. Mọi chức năng không trực tiếp hỗ trợ luồng trên phải được chứng minh giá trị trước khi thêm.

## 2. Người dùng và nhu cầu

| Persona | Nhu cầu chính | Kết quả mong muốn |
|---|---|---|
| Customer | Tìm sự kiện, chọn vé, thanh toán, nhận vé | Mua đúng vé, không bị bán trùng, biết rõ trạng thái giao dịch |
| Organizer Owner | Tạo sự kiện và theo dõi bán vé | Có thể tự cấu hình và vận hành sự kiện |
| Event Manager | Quản lý nội dung, suất diễn, giá và inventory | Thay đổi có kiểm soát, có audit |
| Check-in Staff | Quét và xác minh vé | Phản hồi nhanh, ngăn dùng lại vé |
| Platform Admin | Duyệt organizer/sự kiện, hỗ trợ giao dịch | Quan sát và can thiệp có phân quyền |

## 3. Chỉ số thành công

Các giá trị dưới đây là baseline cần Product và Engineering xác nhận trước pilot:

- Ít nhất 95% phiên checkout hợp lệ có thể hoàn tất mà không cần hỗ trợ thủ công.
- Không phát sinh overbooking trong kiểm thử concurrency và pilot.
- 100% payment callback được xử lý idempotent.
- 100% vé phát hành truy vết được về order và payment hợp lệ.
- Check-in online phản hồi p95 dưới 500 ms trong tải mục tiêu.
- Organizer có thể tạo một sự kiện cơ bản mà không cần chỉnh dữ liệu trực tiếp.

## 3.1. Các quyết định MVP đã chốt

| Chủ đề | Quyết định |
|---|---|
| Guest checkout | **Tắt trong MVP**; Booking API yêu cầu đăng nhập. Default, phương thức xác minh và liên kết order với account cho guest là quyết định còn mở; chưa có toggle. |
| Payment provider baseline sản phẩm | **VNPAY**; thứ tự xử lý/test hiện tại: **PayPal sandbox trước**, VNPAY deferred vì thiếu sandbox |
| Thị trường/currency | **Việt Nam, VND** |
| Inventory mode | Hỗ trợ cả **General Admission** và **Reserved Seating** trong MVP |
| Hold TTL | **15 phút**, tính theo database/server time |
| Payment thành công sau expiry | Không phát hành vé tự động; ghi nhận exception và chuyển sang **chờ hoàn tiền** |
| Organizer/event review | **Có thể cấu hình**; policy quyết định auto-publish hay phải review |

### Quyết định còn mở

| Chủ đề | Trạng thái | Mặc định an toàn cho đến khi chốt |
|---|---|---|
| Refund có tự mở lại inventory | Chưa quyết định | **Không tự động mở bán lại**; cần operator/policy quyết định |
| Quy mô và lịch pilot | Chưa quyết định | NFR hiện là target thiết kế, chưa phải cam kết capacity/SLA |

## 4. Phạm vi chức năng MVP

### 4.1. Identity và quyền

- Customer đăng ký/đăng nhập qua Keycloak; local account bắt buộc hỗ trợ, Google login là tùy chọn.
- Organizer và staff được mời vào organization.
- Các vai trò MVP: `Customer`, `OrganizerOwner`, `EventManager`, `CheckInStaff`, `PlatformAdmin`.
- MFA bắt buộc cho Organizer Owner và Platform Admin.
- Mọi API organizer/admin kiểm tra tenant scope ở server.

### 4.2. Organizer onboarding tối thiểu

- Platform Admin tạo/duyệt organization khi `OrganizationReviewPolicy=Required`; policy `Optional` có thể kích hoạt theo rule/risk tự động.
- Lưu pháp nhân, người liên hệ, thông tin nhận thanh toán cơ bản.
- Trạng thái: `Draft`, `PendingReview`, `Active`, `Suspended`.
- Chưa tự động hóa KYC/AML với nhà cung cấp bên ngoài trong MVP.

### 4.3. Quản lý sự kiện

- Tạo/sửa bản nháp: tên, slug, mô tả, banner, địa điểm, múi giờ, điều khoản.
- Tạo một hoặc nhiều show/session với thời gian mở cửa, bắt đầu và kết thúc.
- Trạng thái event: `Draft`, `PendingReview`, `Published`, `SalesPaused`, `Cancelled`, `Completed`.
- Preview trước khi publish.
- Publish tuân theo `EventReviewPolicy`: `Required` cần Platform Admin duyệt; `Optional` cho phép auto-publish nếu validation/risk rules đạt.

### 4.4. Map và ticket configuration

- Hai loại inventory:
  - `GeneralAdmission`: bán theo số lượng của ticket type/zone.
  - `ReservedSeating`: bán theo seat cụ thể.
- Map Editor hỗ trợ ảnh nền, zone polygon, row/seat metadata và version map.
- Published show tham chiếu một map version bất biến.
- Giá và inventory không được lưu chung với dữ liệu hình học của map.
- Import/export JSON phục vụ vận hành, có schema version và validation.

### 4.5. Discovery và event detail

- Danh sách sự kiện public, lọc theo thời gian, địa điểm và danh mục.
- Tìm kiếm cơ bản bằng database search; chưa yêu cầu Elasticsearch/OpenSearch.
- Trang chi tiết có nội dung, lịch suất diễn, hạng vé và trạng thái bán.
- URL public ổn định, metadata chia sẻ và structured data cơ bản.

### 4.6. Chọn vé và giữ chỗ

- Customer chọn show trước khi chọn vé.
- GA chọn số lượng; reserved seating chọn từng seat.
- Server tạo hold có TTL **15 phút** trong MVP, tính theo database/server time.
- Một seat/unit inventory chỉ thuộc một active hold.
- UI hiển thị countdown nhưng server time là nguồn chính thức.
- Hold hết hạn được giải phóng tự động.
- MVP không hỗ trợ gia hạn hold, trừ khi có ADR bổ sung.

### 4.7. Checkout và order

- Thu thập họ tên, email, số điện thoại và acceptance của điều khoản.
- Server định giá lại từ catalog hiện hành và snapshot giá vào order.
- Tạo order idempotent từ active hold.
- Trạng thái order tối thiểu: `PendingPayment`, `Paid`, `Expired`, `Cancelled`, `Refunded`.
- Customer xem được trạng thái order và lịch sử đơn của chính mình.

### 4.8. Payment

- Baseline sản phẩm trước cập nhật là **VNPAY**. Theo chỉ thị 21/10/2026, xử lý và kiểm thử **PayPal sandbox trước**; VNPAY provider integration/acceptance tạm ngưng vì thiếu sandbox. Không xem PayPal sandbox pass là phê duyệt provider production.
- Tạo payment attempt với idempotency key.
- Xác minh chữ ký webhook và lưu raw event an toàn để audit/replay.
- Redirect từ provider không được xem là bằng chứng thanh toán thành công.
- Vé chỉ phát hành sau khi server xử lý payment success hợp lệ.
- Nếu VNPAY báo thành công sau khi order/hold đã hết hạn, hệ thống không tự phát hành vé hoặc chiếm lại inventory; tạo payment exception `LateSuccessRefundPending` và chờ hoàn tiền.
- Refund toàn phần do Platform Admin khởi tạo: số tiền bằng toàn bộ `PaymentAttempt.AmountMinor` của attempt; API chưa hỗ trợ partial refund. Vé đã check-in chặn refund mặc định; override cần reason và audit. Policy refund sau check-in và việc mở lại inventory vẫn chờ owner quyết.

### 4.9. Ticket và check-in

- Mỗi admission unit phát hành một ticket ID duy nhất.
- QR MVP là token được ký, không chứa PII rõ ràng.
- Customer xem QR trong SPA và có thể nhận email xác nhận.
- Check-in online kiểm tra chữ ký, event/show, trạng thái ticket và chống dùng lại.
- Check-in staff chỉ truy cập event được phân công.
- Offline multi-scanner sync và QR động là Phase 2 sau threat model riêng.

### 4.10. Organizer operations

- Dashboard cơ bản: số vé bán, doanh thu gross, order theo trạng thái, check-in count.
- Danh sách order có tìm kiếm theo code/email/phone với masking phù hợp.
- Export CSV được audit và giới hạn quyền.
- Pause/resume sales ở cấp event/show/ticket type.

### 4.11. Platform administration

- Duyệt/suspend organization và event.
- Tra cứu order/payment/ticket để hỗ trợ.
- Refund toàn phần có reason và audit.
- Không cho admin sửa trực tiếp trạng thái payment/ticket bằng thao tác không có workflow.

## 5. Ngoài phạm vi MVP

- Recommendation/collaborative filtering.
- Elasticsearch/OpenSearch và fuzzy search nâng cao.
- Dynamic pricing, presale phức tạp, combo và promotion engine tổng quát.
- Nhiều payment provider đồng thời, installment và settlement tự động hoàn chỉnh.
- Ticket transfer/resale marketplace.
- Apple Wallet/Google Wallet.
- QR động TOTP, offline check-in nhiều cổng và LAN mesh.
- Virtual waiting room, bot scoring nâng cao và active-active multi-region.
- Native iOS/Android apps.
- Yêu cầu phải triển khai bằng microservices; MVP có thể dùng modular monolith với ranh giới domain rõ ràng.

## 6. Luồng nghiệp vụ chính

### 6.1. Publish event

1. Organizer tạo event draft và show.
2. Organizer tạo ticket configuration và map version nếu cần.
3. Hệ thống validate thời gian, giá, capacity, map và policy.
4. Nếu review policy yêu cầu, Organizer gửi duyệt và Platform Admin approve.
5. Nếu review optional, hệ thống auto-approve khi validation/risk rules đạt; trường hợp bị flag vẫn chuyển review thủ công.
6. Hệ thống publish public snapshot và mở bán theo `salesStartAt`.

### 6.2. Purchase ticket

1. Customer mở event và chọn show.
2. SPA tải map/ticket snapshot và inventory status.
3. Customer chọn vé; server tạo hold.
4. Customer nhập thông tin checkout.
5. Server định giá lại, tạo order và payment attempt.
6. Provider xử lý thanh toán và gửi webhook.
7. Server đánh dấu order `Paid`, chuyển inventory sang `Sold` và phát hành ticket.
8. Customer thấy kết quả từ order status API.

### 6.3. Check-in

1. Staff đăng nhập và chọn event/show được phân công.
2. Scanner đọc QR.
3. Server xác minh token và ticket state.
4. Nếu hợp lệ, tạo check-in record atomic và trả `Accepted`.
5. Nếu đã dùng/sai show/revoked, trả reason code rõ ràng.

## 7. Business rules bắt buộc

- Tiền lưu bằng integer minor unit và currency ISO; không dùng floating point.
- Mọi timestamp lưu UTC; múi giờ event chỉ dùng hiển thị và rule lịch.
- Capacity không được giảm xuống dưới số đã bán/đang giữ hợp lệ.
- Published map version không sửa tại chỗ; thay đổi tạo version mới và có migration plan.
- Một payment provider event chỉ được áp dụng một lần về mặt nghiệp vụ.
- Ticket không được phát hành trước payment success đã xác minh.
- Refund/revoke/check-in đều có audit actor, timestamp và reason.

## 8. Acceptance criteria cấp MVP

- Hai customer đồng thời không thể hold/mua cùng một reserved seat.
- Retry cùng idempotency key không tạo thêm hold/order/payment.
- Webhook gửi lặp không phát hành thêm ticket.
- Hold hết hạn trả inventory về available mà không hủy order đã paid.
- Customer không truy cập order/ticket của customer khác.
- Organizer A không truy cập dữ liệu Organizer B.
- Check-in đồng thời cùng ticket chỉ có đúng một request thành công.
- Publish bị từ chối khi map/capacity/ticket configuration không hợp lệ.
- Toàn bộ thao tác tài chính và quyền cao có audit log.

## 9. Giả định cần xác nhận

- Quy mô pilot: số seat/event, concurrent viewers và booking requests/second.
- Chính sách refund, xuất hóa đơn và thời hạn lưu PII.
- SLA webhook/settlement và quy trình refund của VNPAY.
- Guest checkout có bật về sau không, default ở platform/event là gì, xác minh bằng email hay OTP điện thoại, và order được liên kết với account ra sao. Trong MVP guest checkout đang tắt.
- Rule/risk threshold để auto-publish organizer/event khi review optional.

## 10. Definition of Done cho một capability

Một capability chỉ hoàn thành khi có:

- User story và acceptance criteria được Product duyệt.
- API/data contract được review.
- Authorization và audit rules được xác định.
- Unit, integration và end-to-end tests cho happy/failure paths.
- Metrics, logs, alert và runbook tối thiểu.
- Security/privacy review theo mức rủi ro.
- Tài liệu vận hành và rollback nếu có migration/deployment rủi ro.
