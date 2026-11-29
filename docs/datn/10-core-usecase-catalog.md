# Danh mục use case cốt lõi cho báo cáo ĐATN

Tài liệu này **đóng băng** tập use case sẽ trình bày đầy đủ (đặc tả + sequence + diagram) trong báo cáo.
Không sửa DOCX, không sửa diagram. Mọi mã/tên UC lấy nguyên từ repo, không đặt mới.

> **Cập nhật sau khi chốt Chương IV:** báo cáo đặc tả 24/29 use case. Năm use case dưới đây là bước
> trung gian hoặc bước đọc lại của use case khác nên được **gộp** vào use case tương ứng thay vì
> trình bày riêng, nhằm giữ Chương IV trong giới hạn số trang của quy định:
>
> | UC bị gộp | Gộp vào | Lý do |
> |---|---|---|
> | UC07-05 Xem sức chứa / trạng thái ghế | UC07-03 | Truy vấn phụ, đã có trong luồng xem sơ đồ ghế |
> | UC07-08 Chọn suất diễn để mua vé | UC11-01 | Bước trung gian ở client, phát sinh `POST /api/booking/holds` |
> | UC07-09 Chọn ghế / vé không đánh số | UC11-01 | Bước trung gian ở client, trùng đầu vào của UC11-01 |
> | UC11-08 Xem trạng thái / chi tiết đơn | UC11-03, UC11-05 | Bước đọc lại của báo giá và đơn hàng |
> | UC12-06 Xem kết quả trở về từ cổng | UC11-05 | Dùng lại `GET /api/booking/orders/{id}` |
>
> Sơ đồ use case của nhóm 07 vẫn hiển thị đủ 6 UC để bảo toàn bức tranh tổng thể;
> chương IV giải thích rõ điểm này ở mục 4.0.

Nguồn đối chiếu:

- `docs/diagrams/usecase/README.md` — 28 nhóm, 284 use case, 42 trang
- `docs/diagrams/usecase/TRACEABILITY.md` — actor, source, dòng code
- `docs/diagrams/usecase/COVERAGE.md` — phạm vi và giới hạn kiểm kê
- `docs/diagrams/sequence/README.md` — ánh xạ 1:1 UC ↔ sequence
- `docs/datn/09-diagrams-and-screenshots.md` — cách tổ chức chương đã chốt

---

## 1. Tiêu chí chọn

### 1.1. Tiêu chí nhận vào

| # | Tiêu chí | Cách kiểm tra |
|---|---|---|
| C1 | Có mã UC chính thức trong `uc-full-he-thong.drawio` | Tra `TRACEABILITY.md` |
| C2 | Có sequence đúng mã, 1:1 | `sequence/by-usecase/seq-<MÃ>.drawio` + PNG tồn tại |
| C3 | Có use case diagram của nhóm | Trang `NN.1` trong `uc-full-he-thong.drawio` |
| C4 | Nằm trên một trục của hành trình chính | Chuẩn bị → công bố → khám phá → giữ chỗ → thanh toán → vé → check-in |
| C5 | Có source code xác định | Cột source trong `TRACEABILITY.md` |
| C6 | Là bước bắt buộc hoặc đại diện, không phải biến thể | Xem tiêu chí loại |

### 1.2. Tiêu chí loại

| # | Tiêu chí loại | Ghi chú |
|---|---|---|
| L1 | API legacy / transport cũ | `legacy-map`, SSE `availability-stream` |
| L2 | Chức năng demo, benchmark, test | `/map`, payment test, theme admin |
| L3 | Vận hành nội bộ, không thuộc hành trình khách | audit, outbox, đối soát payout, cấu hình queue |
| L4 | Biến thể/nhánh lỗi đã nằm trong UC khác | hủy giữ chỗ, hủy đơn, từ chối duyệt |
| L5 | Bước kỹ thuật thuần (`«include»`) đã mô tả trong UC cha | xác minh chữ ký QR, kiểm tra quyền cổng |
| L6 | Nhóm nền tảng ngoài phạm vi bán vé | tài khoản, vai trò, tổ chức, media, thông báo |

Nguyên tắc: **không chọn UC nào chưa tìm được sequence khớp mã**. Nếu thiếu sequence thì UC đó bị loại và ghi vào mục 5.

---

## 2. Danh mục UC cốt lõi (đóng băng — 29 UC)

Cột *Diagram* là tên trang trong `docs/diagrams/usecase/uc-full-he-thong.drawio`.
Cột *Sequence* là file trong `docs/diagrams/sequence/by-usecase/`, kèm số message theo `sequence/README.md`.

### 2.1. Luồng A — Quản lý và công bố sự kiện

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC08-05 | Tạo sự kiện nháp | 08 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC08-05` · 76 msg | 08.1 | `Ticketing.Catalog/Api/Controllers/EventsController.cs:223` |
| UC08-07 | Gửi duyệt / công bố sự kiện theo cấu hình | 08 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC08-07` · 95 msg | 08.1 | `EventsController.cs:283` |
| UC08-08 | Duyệt hoặc từ chối sự kiện | 08 | Quản trị viên / vận hành | `seq-UC08-08` · 103 msg | 08.1 | `EventsController.cs:301` |

### 2.2. Luồng B — Sơ đồ địa điểm

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC09-01 | Tạo địa điểm tổ chức | 09 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC09-01` · 31 msg | 09.1 | `Ticketing.Catalog/Api/Controllers/VenuesController.cs:52` |
| UC09-06 | Thiết kế và lưu khu vực, hàng, ghế, ảnh nền | 09 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC09-06` · 52 msg | 09.1 | `Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:147` |
| UC09-07 | Tạo phiên bản snapshot của sơ đồ | 09 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC09-07` · 81 msg | 09.1 | `VenueMapsController.cs:231` |

### 2.3. Luồng C — Suất diễn và hạng vé

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC10-01 | Tạo suất diễn | 10 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC10-01` · 50 msg | 10.1 | `Ticketing.Catalog/Api/Controllers/ShowsController.cs:85` |
| UC10-03 | Gán phiên bản sơ đồ cho suất diễn | 10 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC10-03` · 49 msg | 10.1 | `ShowsController.cs:125` |
| UC10-04 | Tạo hạng vé | 10 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC10-04` · 91 msg | 10.1 | `Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:47` |

### 2.4. Luồng D — Khám phá và chọn vé

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC07-01 | Tìm kiếm, lọc và duyệt danh sách sự kiện | 07 | Khách chưa đăng nhập, Người mua vé | `seq-UC07-01` · 12 msg | 07.1 | `Ticketing.Catalog/Api/Controllers/EventsController.cs:66` |
| UC07-02 | Xem chi tiết sự kiện công khai | 07 | Khách chưa đăng nhập, Người mua vé | `seq-UC07-02` · 13 msg | 07.1 | `EventsController.cs:115` |
| UC07-03 | Xem sơ đồ ghế của suất diễn | 07 | Khách chưa đăng nhập, Người mua vé | `seq-UC07-03` · 43 msg | 07.1 | `ShowsController.cs:47` |
| UC07-05 | Xem sức chứa / trạng thái ghế hiện tại | 07 | Khách chưa đăng nhập, Người mua vé | `seq-UC07-05` · 16 msg | 07.1 | `Ticketing.Inventory/Api/InventoryEndpoints.cs:31` |
| UC07-08 | Chọn suất diễn để mua vé | 07 | Người mua vé | `seq-UC07-08` · 3 msg | 07.1 | `frontend/src/catalog/EventDetailPage.tsx:295` |
| UC07-09 | Chọn ghế hoặc số lượng vé không đánh số | 07 | Người mua vé | `seq-UC07-09` · 3 msg | 07.1 | `frontend/src/catalog/EventDetailPage.tsx:318` |

### 2.5. Luồng E — Giữ chỗ và tạo đơn

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC11-01 | Giữ chỗ ghế / vé GA | 11 | Người mua vé | `seq-UC11-01` · 165 msg | 11.1 | `Ticketing.Booking/Api/BookingPublicEndpoints.cs:44` |
| UC11-03 | Xem báo giá, phí và tổng tiền máy chủ | 11 | Người mua vé | `seq-UC11-03` · 97 msg | 11.1 | `BookingPublicEndpoints.cs:46` |
| UC11-05 | Tạo đơn mua vé từ giữ chỗ | 11 | Người mua vé | `seq-UC11-05` · 144 msg | 11.1 | `BookingPublicEndpoints.cs:48` |
| UC11-10 | Nhập thông tin người mua và chấp thuận điều khoản | 11 | Người mua vé | `seq-UC11-10` · 8 msg | 11.1 | `Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:202` |
| UC11-08 | Xem trạng thái / chi tiết đơn mua vé | 11 | Người mua vé | `seq-UC11-08` · 18 msg | 11.1 | `BookingPublicEndpoints.cs:51` |

### 2.6. Luồng F — Thanh toán PayPal

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC12-03 | Tạo checkout PayPal | 12 | Người mua vé, PayPal | `seq-UC12-03` · 121 msg | 12.1 | `Ticketing.Payment/Api/PaymentEndpoints.cs:48` |
| UC12-04 | Yêu cầu capture giao dịch PayPal | 12 | Người mua vé, PayPal | `seq-UC12-04` · 53 msg | 12.1 | `PaymentEndpoints.cs:49` |
| UC12-05 | Tiếp nhận và xác minh webhook PayPal | 12 | PayPal | `seq-UC12-05` · 223 msg | 12.1 | `PaymentEndpoints.cs:50` |
| UC12-06 | Xem kết quả trở về từ cổng và trạng thái máy chủ | 12 | Người mua vé | `seq-UC12-06` · 13 msg | 12.1 | `frontend/src/payment/OrderStatusCard.tsx:26` |

### 2.7. Luồng G — Vé, QR và check-in

| UC ID | Tên use case | Nhóm | Actor | Sequence | Diagram | Source |
|---|---|---|---|---|---|---|
| UC13-01 | Xem ví vé và chi tiết vé đã mua | 13 | Người mua vé | `seq-UC13-01` · 38 msg | 13.1 | `Ticketing.Ticketing/Api/TicketingEndpoints.cs:25` |
| UC13-02 | Xem mã QR của vé thuộc sở hữu | 13 | Người mua vé | `seq-UC13-02` · 62 msg | 13.1 | `TicketingEndpoints.cs:31` |
| UC14-05 | Tạo cổng soát vé | 14 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC14-05` · 60 msg | 14.1 | `Ticketing.Admission/Api/AdmissionEndpoints.cs:89` |
| UC14-02 | Phân công nhân viên cho suất và cổng | 14 | Ban tổ chức (owner/thành viên có quyền) | `seq-UC14-02` · 96 msg | 14.1 | `AdmissionEndpoints.cs:72` |
| UC15-01 | Quét QR và ghi nhận check-in trực tuyến | 15 | Nhân viên soát vé | `seq-UC15-01` · 139 msg | 15.1 | `AdmissionEndpoints.cs:40` |

---

## 3. Tổng số theo nhóm

| Nhóm | Tên nhóm | Tổng UC | UC chọn | UC loại |
|---|---|---:|---:|---:|
| 01 | Đăng ký, đăng nhập và khôi phục tài khoản | 8 | 0 | 8 |
| 02 | Quản lý hồ sơ, MFA và phiên đăng nhập | 14 | 0 | 14 |
| 03 | Quản trị tài khoản người dùng | 11 | 0 | 11 |
| 04 | Quản trị vai trò và quyền | 15 | 0 | 15 |
| 05 | Quản lý tổ chức | 7 | 0 | 7 |
| 06 | Quản lý thành viên và quyền tổ chức | 15 | 0 | 15 |
| 07 | Khám phá sự kiện và chọn vé | 10 | **6** | 4 |
| 08 | Quản lý và duyệt sự kiện | 11 | **3** | 8 |
| 09 | Quản lý địa điểm và sơ đồ ghế | 7 | **3** | 4 |
| 10 | Quản lý suất diễn và hạng vé | 6 | **3** | 3 |
| 11 | Giữ chỗ và đặt đơn mua vé | 10 | **5** | 5 |
| 12 | Thanh toán và xác nhận từ cổng | 6 | **4** | 2 |
| 13 | Xem và phát hành vé QR | 2 | **2** | 0 |
| 14 | Vận hành cổng và phân công soát vé | 9 | **2** | 7 |
| 15 | Soát vé trực tuyến, ngoại tuyến và Android | 11 | **1** | 10 |
| 16 | Vận hành đơn hàng và phát hành thủ công | 5 | 0 | 5 |
| 17 | Theo dõi bán vé, báo cáo và người tham dự | 9 | 0 | 9 |
| 18 | Đối soát thanh toán, ngoại lệ và hoàn tiền | 5 | 0 | 5 |
| 19 | Quản lý chính sách phí | 7 | 0 | 7 |
| 20 | Đối soát và ghi nhận chi trả | 9 | 0 | 9 |
| 21 | Quản lý, tải lên và sử dụng media | 15 | 0 | 15 |
| 22 | Quản lý thông báo cá nhân và thiết bị | 11 | 0 | 11 |
| 23 | Quản lý template và phiên bản thông báo | 8 | 0 | 8 |
| 24 | Cấu hình, tạo và lên lịch thông báo | 9 | 0 | 9 |
| 25 | Giám sát, audit và vận hành hàng chờ | 12 | 0 | 12 |
| 26 | Xử lý tự động theo thời gian và sự kiện | 25 | 0 | 25 |
| 27 | Tích hợp máy và chức năng hỗ trợ / thử nghiệm | 11 | 0 | 11 |
| 28 | Tự động thông báo và xử lý media | 16 | 0 | 16 |
| **Tổng** | | **284** | **29** | **255** |

Kiểm tra: 6+3+3+3+5+4+2+2+1 = **29**. 284 − 29 = **255**.

---

## 4. Danh sách đóng băng

29 mã, dùng nguyên cho phần đặc tả use case của báo cáo:

```
UC07-01  UC07-02  UC07-03  UC07-05  UC07-08  UC07-09
UC08-05  UC08-07  UC08-08
UC09-01  UC09-06  UC09-07
UC10-01  UC10-03  UC10-04
UC11-01  UC11-03  UC11-05  UC11-08  UC11-10
UC12-03  UC12-04  UC12-05  UC12-06
UC13-01  UC13-02
UC14-02  UC14-05
UC15-01
```

Thứ tự trình bày đề xuất: theo dòng thời gian nghiệp vụ
(08 → 09 → 10 → 07 → 11 → 12 → 13 → 14 → 15), không theo thứ tự mã.

---

## 5. Use case loại khỏi phạm vi

### 5.1. Nhóm 07–15 (nhóm có UC được chọn)

| Nhóm | UC loại | Lý do |
|---|---|---|
| 07 | UC07-04 | L1 — `GET /legacy-map`, API sơ đồ thế hệ cũ, không còn là đường chính |
| 07 | UC07-06 | L1 — SSE `availability-stream`, transport legacy cạnh SignalR |
| 07 | UC07-07 | L6 — theo dõi realtime bằng SignalR là bước bổ trợ; đã mô tả trong UC07-05 |
| 07 | UC07-10 | L6 — trang điều khoản là nội dung tĩnh, không phải bước bán vé |
| 08 | UC08-01, UC08-02 | L3 — tra cứu sự kiện cho quản trị, không thuộc hành trình khách |
| 08 | UC08-03, UC08-04 | L3 — xem sự kiện của BTC; đã ngầm định trong UC08-05/08-07 |
| 08 | UC08-06 | L4 — cập nhật bản nháp là biến thể của UC08-05 |
| 08 | UC08-09 | L4 — hủy sự kiện là nhánh ngoại lệ |
| 08 | UC08-10 | L6 — nhân bản sự kiện, tiện ích không cốt lõi |
| 08 | UC08-11 | L6 — sao chép link, thao tác UI phụ |
| 09 | UC09-02 | L4 — cập nhật địa điểm là biến thể của UC09-01 |
| 09 | UC09-03 | L3 — xem địa điểm, truy vấn phụ trợ |
| 09 | UC09-04 | L3 — đọc sơ đồ đang chỉnh sửa, bước trung gian của UC09-06 |
| 09 | UC09-05 | L3 — xem snapshot lẻ; UC09-07 đã bao quát việc tạo snapshot |
| 10 | UC10-02 | L4 — hủy suất diễn, nhánh ngoại lệ |
| 10 | UC10-05 | L6 — cập nhật giá/sức chứa sau khi tạo; không thuộc happy path công bố |
| 10 | UC10-06 | L4 — đóng bán hạng vé, bước cuối vòng đời |
| 11 | UC11-02 | L3 — xem giữ chỗ, truy vấn phụ trợ cho UC11-03/UC11-05 |
| 11 | UC11-04 | L4 — hủy giữ chỗ, nhánh ngoại lệ |
| 11 | UC11-06 | L4 — hủy đơn chưa thanh toán, nhánh ngoại lệ |
| 11 | UC11-07 | L3 — lịch sử đơn, không thuộc luồng mua |
| 11 | UC11-09 | L6 — biên nhận; chỉ có sau khi đơn đã thanh toán |
| 12 | UC12-01 | L2/L6 — tạo thanh toán VNPAY; provider đang hoãn (`Payment:Vnpay:Enabled=false`) |
| 12 | UC12-02 | L2/L6 — IPN VNPAY, cùng lý do trên |
| 14 | UC14-01 | L3 — xem suất diễn để cấu hình cổng, truy vấn phụ trợ |
| 14 | UC14-03 | L3 — xem danh sách phân công |
| 14 | UC14-04 | L4 — thu hồi phân công, nhánh ngoại lệ |
| 14 | UC14-06 | L3 — tra cứu nhân viên tổ chức |
| 14 | UC14-07 | L3 — xem danh sách cổng |
| 14 | UC14-08 | L4 — vô hiệu hóa cổng |
| 14 | UC14-09 | L4 — kích hoạt lại cổng |
| 15 | UC15-02 | L3 — xem suất/cổng được phân công |
| 15 | UC15-03 … UC15-06 | L3 — toàn bộ nhánh soát **ngoại tuyến**; báo cáo chỉ trình bày luồng online |
| 15 | UC15-07 | L5 — kiểm tra chữ ký QR, là bước `«include»` bên trong UC15-01 |
| 15 | UC15-08 | L5 — kiểm tra cổng và quyền phân công, cũng là bước trong UC15-01 |
| 15 | UC15-09 | L3 — quét khi mất mạng, thuộc nhánh offline |
| 15 | UC15-10 | L3 — cấu hình server cho app Android |
| 15 | UC15-11 | L3 — cấp quyền camera trong Android WebView |

### 5.2. Nhóm 01–06 (0 UC được chọn)

| Nhóm | Tổng | Lý do loại |
|---|---:|---|
| 01 | 8 | L6 — đăng ký/đăng nhập/xác nhận email/quên mật khẩu. Là **tiền điều kiện** của UC11-01, không thuộc phạm vi hạch toán |
| 02 | 14 | L6 — hồ sơ, MFA, phiên đăng nhập |
| 03 | 11 | L3 — quản trị tài khoản người dùng |
| 04 | 15 | L3 — vai trò và quyền |
| 05 | 7 | L3 — tổ chức |
| 06 | 15 | L3 — thành viên và quyền tổ chức |

### 5.3. Nhóm 16–28 (0 UC được chọn)

| Nhóm | Tổng | Lý do loại |
|---|---:|---|
| 16 | 5 | L3 — vận hành đơn, phát hành vé thủ công, đối soát |
| 17 | 9 | L3 — báo cáo, thống kê, người tham dự |
| 18 | 5 | L3 — đối soát thanh toán, ngoại lệ, hoàn tiền |
| 19 | 7 | L3 — chính sách phí |
| 20 | 9 | L3 — ghi nhận chi trả |
| 21 | 15 | L6 — media |
| 22 | 11 | L6 — thông báo cá nhân và thiết bị |
| 23 | 8 | L6 — template thông báo |
| 24 | 9 | L6 — cấu hình/lên lịch thông báo |
| 25 | 12 | L3 — giám sát, audit, hàng chờ |
| 26 | 25 | L3 — worker tự động theo thời gian/sự kiện |
| 27 | 11 | L2 — tích hợp máy, chức năng hỗ trợ/thử nghiệm |
| 28 | 16 | L3 — automation thông báo và media |

---

## 6. Điểm chưa xác minh

| # | Điểm chưa xác minh | Ảnh hưởng |
|---|---|---|
| 1 | PayPal sandbox chưa cấu hình trong `.env` → chưa có bằng chứng runtime cho UC12-03…UC12-06 | Đặc tả chỉ dựa trên source; không có ảnh/log giao dịch |
| 2 | VNPAY `Payment:Vnpay:Enabled=false` → UC12-01/02 bị loại | Báo cáo chỉ trình bày một provider |
| 3 | Nhánh soát vé ngoại tuyến (UC15-03…06, 15-09) bị loại | UC15-01 chỉ mô tả luồng **online**; cần ghi rõ giới hạn |
| 4 | Số message trong cột *Sequence* lấy từ `sequence/README.md`, là cấu trúc tĩnh | Không phải trace runtime |
| 5 | Actor "Ban tổ chức (owner/thành viên có quyền)" là actor nghiệp vụ | Quyền thực tế theo permission + scope từng endpoint; sơ đồ không thay ma trận phân quyền |
| 6 | UC09-06/UC09-07 (thiết kế sơ đồ, snapshot) chưa xác minh render với ảnh nền thật | Cần kiểm tra lại khi viết đặc tả |
| 7 | UC07-08/UC07-09 chỉ có 3 message, là thao tác UI thuần | Đặc tả cần bám `EventDetailPage.tsx`, không suy diễn thêm bước server |
| 8 | Báo cáo mẫu `Ngô Thị Ái Nhi_ 0020868.docx` chỉ dùng tham khảo **cách tổ chức** | Không lấy nội dung nghiệp vụ, không lấy mã UC của báo cáo đó |

---

## 7. Cổng duyệt

| Điều kiện | Trạng thái |
|---|---|
| Danh sách ID đã đóng băng (mục 4) | ✅ 29 mã |
| Mọi UC có sequence 1:1 đúng mã | ✅ 29/29 (`seq-<MÃ>.drawio` + `.png`) |
| Nhóm diagram xác định cho mọi UC | ✅ 9 trang: 07.1, 08.1, 09.1, 10.1, 11.1, 12.1, 13.1, 14.1, 15.1 |
| UC ngoài phạm vi có liệt kê + lý do | ✅ mục 5 |
| Điểm chưa xác minh nêu rõ | ✅ mục 6 |
| Không sửa DOCX/diagram | ✅ chỉ thêm tài liệu này |

**Kết luận cổng:** đạt. Tập 29 UC đủ để kể một mạch từ lúc BTC tạo sự kiện đến khi khách check-in tại cổng.