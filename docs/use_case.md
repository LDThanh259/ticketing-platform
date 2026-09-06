# Phạm vi chức năng nền tảng bán vé sự kiện

> **Vai trò tài liệu:** Mô tả phạm vi nghiệp vụ mục tiêu (product capability map). Đây chưa phải tập use case chi tiết hay cam kết toàn bộ tính năng sẽ nằm trong MVP.

Các PoC Map Editor và Preview Booking chỉ kiểm chứng hai lát cắt nhỏ của phạm vi này. Xem bản đồ tài liệu tại [`README.md`](README.md) và quyết định SPA-first tại [`00-tong-quan/kien-truc-tong-the.md`](00-tong-quan/kien-truc-tong-the.md).

---

## 1. PHÂN HỆ NGƯỜI DÙNG (CUSTOMER APPS & WEB)

### 1.1. Discovery & Search Engine (Khám phá & Tìm kiếm)

**Search & Filter**
- Full-text search (Elasticsearch/OpenSearch) theo: tên sự kiện, tên nghệ sĩ/diễn giả, địa điểm, ban tổ chức
- Tìm kiếm chịu lỗi chính tả (fuzzy search), không phân biệt dấu tiếng Việt (VD: "concho" ra kết quả "concert")
- Faceted Search (lọc đa tiêu chí kết hợp AND/OR): thành phố/quận, danh mục (Âm nhạc, Hội thảo, Thể thao, Sân khấu, Triển lãm...), khoảng ngày diễn ra, khoảng giá vé, tình trạng vé (còn vé/sắp hết/đã bán hết)
- Sắp xếp kết quả: liên quan nhất, giá thấp-cao, sắp diễn ra, phổ biến nhất
- Auto-complete/Suggestion: gợi ý từ khóa hot, sự kiện trending khi gõ, lưu lịch sử tìm kiếm gần đây
- Trang danh mục (Category Landing Page) SEO-friendly cho từng loại sự kiện, từng thành phố

**Personalization Feed**
- Feed cá nhân hóa dựa trên: lịch sử mua vé, danh mục yêu thích, sự kiện đã xem, vị trí địa lý (Geo-IP/GPS)
- Gợi ý "Có thể bạn quan tâm" dựa trên collaborative filtering
- Thông báo sự kiện mới từ nghệ sĩ/BTC đã follow
- Bản đồ sự kiện gần đây (Map view) theo vị trí hiện tại

**Trang chi tiết sự kiện**
- Banner, gallery ảnh/video, mô tả rich-text, thông tin BTC
- Lịch các suất diễn (nếu có nhiều suất/ngày), chọn suất trước khi mua vé
- Bảng giá vé theo hạng, số lượng còn lại (hiển thị dạng "Sắp hết vé" khi dưới ngưỡng)
- Chính sách vé (đổi trả, độ tuổi, quy định mang theo)
- Chia sẻ mạng xã hội, bản đồ chỉ đường đến địa điểm
- Đánh giá/bình luận sự kiện (nếu áp dụng)

### 1.2. Interactive Seatmap & Ticket Selection (Sơ đồ ghế & Chọn vé)

**Sơ đồ ghế tương tác**
- Render bằng SVG/Canvas theo cấu trúc: Khu vực (Zone/Block) → Hàng (Row) → Ghế (Seat)
- Zoom/pan trên sơ đồ, xem trước góc nhìn sân khấu từ khu vực đã chọn (View from seat)
- Responsive cho cả web và mobile, hỗ trợ thao tác chạm (pinch-to-zoom)
- Legend màu sắc chú thích trạng thái và hạng vé

**Trạng thái ghế Real-time (WebSocket/SSE)**
- `Available` – Ghế trống (xanh)
- `Holding` – Đang có người giữ tạm thời (vàng)
- `Sold` – Đã bán (xám)
- `Locked/VIP` – Khóa kỹ thuật, giữ chỗ báo chí/tài trợ (đỏ)
- `Selected` – Đang được chính người dùng hiện tại chọn (highlight riêng)
- Đồng bộ trạng thái tức thời giữa nhiều tab/thiết bị của các user khác nhau đang xem cùng sơ đồ

**Vé không đánh số (General Admission)**
- Select-box chọn số lượng theo từng hạng vé (Standard, VIP, Combo...)
- Giới hạn số vé tối đa/đơn hàng (VD: 4-6 vé) để hạn chế đầu cơ
- Giới hạn số vé tối đa/tài khoản trong toàn bộ sự kiện (kiểm tra theo CCCD/SĐT nếu cần)
- Hiển thị số lượng vé còn lại theo hạng

### 1.3. Inventory Locking & Booking Engine (Giữ vé & Đặt hàng)

**Distributed Lock & TTL Holding**
- Khi chọn ghế/vé: server tạo Hold với TTL 15 phút trong MVP
- Cơ chế transaction/conditional update phải tránh race condition khi nhiều người cùng chọn một ghế; Redis chỉ được thêm theo ADR và benchmark
- Đếm ngược (Countdown) hiển thị ở Frontend, cảnh báo khi còn dưới 2 phút
- Tự động release ghế về `Available` khi hết TTL mà chưa thanh toán, kèm bắn sự kiện realtime cập nhật lại sơ đồ cho toàn bộ user đang xem
- Cho phép gia hạn thời gian giữ vé một lần trong bước nhập thông tin thanh toán (tùy chọn)

**Cart & Checkout**
- Tính giá: Giá vé gốc + Phí dịch vụ (Platform fee) + Phí thanh toán (nếu có) − Mã giảm giá
- Form nhập thông tin người mua: họ tên, SĐT, email, và Custom Field theo yêu cầu BTC (size áo, câu hỏi khảo sát, CCCD nếu vé định danh)
- Validate mã giảm giá: giới hạn lượt dùng toàn sàn, giới hạn lượt dùng/user, áp dụng theo hạng vé cụ thể, kiểm tra thời gian hiệu lực
- Chọn phương thức nhận vé (App/Email/giao tận nơi nếu có vé cứng)
- Điều khoản & điều kiện, checkbox xác nhận trước khi thanh toán

### 1.4. Payment Integration (Cổng thanh toán)

- Tích hợp đa cổng: VNPAY, MoMo, ZaloPay, ShopeePay, thẻ quốc tế Visa/Mastercard (qua Stripe/CyberSource), chuyển khoản ngân hàng (QR VietQR)
- Idempotency Key cho mỗi request thanh toán để tránh tạo đơn trùng
- Webhook Handling: xử lý IPN/Webhook bất đồng bộ, retry-safe, xác thực chữ ký (signature) từ cổng thanh toán
- Auto-cancel đơn hàng khi hết thời gian giữ vé mà chưa nhận Webhook thành công, tự động hoàn ghế
- Trang trạng thái đơn hàng (Pending/Paid/Failed/Cancelled) với polling hoặc realtime update
- Hỗ trợ thanh toán trả góp/QR động tùy đối tác (mở rộng)

### 1.5. Digital Ticket Management (Ví vé cá nhân)

- Sinh mã QR mã hóa duy nhất (Unique Encrypted QR) ngay khi đơn hàng chuyển trạng thái `PAID`
- QR động: mã xoay theo chuẩn TOTP mỗi 30–60 giây trên App, hoặc mã tĩnh mã hóa HMAC chống giả mạo/chụp ảnh màn hình
- Tải vé dạng PDF, tích hợp Apple Wallet/Google Wallet
- Gửi xác nhận đơn hàng kèm QR qua Email/SMS/Zalo ZNS
- Trang "Vé của tôi": danh sách vé đã mua, lịch sử giao dịch, trạng thái từng vé (chưa dùng/đã check-in)
- Chuyển nhượng vé (Ticket Transfer): đổi tên/SĐT/email người sở hữu nếu BTC bật tính năng, có log lịch sử chuyển nhượng
- Yêu cầu hoàn/đổi vé (Refund Request) từ phía người dùng khi sự kiện cho phép

---

## 2. PHÂN HỆ BAN TỔ CHỨC (EVENT ORGANIZER DASHBOARD)

### 2.1. Event Creation & Seatmap Builder (Khởi tạo sự kiện)

**Wizard tạo sự kiện**
- Bước 1 – Thông tin chung: tên, banner/ảnh bìa, mô tả rich-text (WYSIWYG), thời gian, địa điểm (tích hợp Google Maps), danh mục, giấy phép biểu diễn (upload file)
- Bước 2 – Cấu hình suất diễn (Show/Session): một sự kiện có thể có nhiều suất theo ngày/giờ, mỗi suất có sơ đồ ghế và giá riêng
- Bước 3 – Cấu hình hạng vé & giá
- Bước 4 – Review & Submit để Admin duyệt

**Seatmap Builder**
- Công cụ kéo-thả thiết kế sơ đồ: vẽ sân khấu, phân khu (VIP, Standard, GA), vẽ hàng ghế, đánh số ghế tự động/thủ công
- Import sơ đồ có sẵn từ template hoặc clone từ sự kiện trước
- Thiết lập chính sách giá theo từng Zone/hạng vé, giá riêng theo suất diễn
- Đặt giới hạn số ghế/vé bán ra cho từng hạng (Sale limit)

**Ticket Release Strategy**
- Cấu hình lịch mở/đóng bán riêng cho từng hạng vé (VD: Early Bird mở ngày X, Vé thường mở ngày Y)
- Presale riêng cho nhóm khách hàng có mã mời (Access Code/Presale Password)
- Giữ chỗ nội bộ (Hold seats) cho báo chí, tài trợ, khách mời — không hiển thị công khai

### 2.2. Promotion & Campaign Management

- Tạo mã giảm giá công khai (hiển thị tự động) hoặc riêng tư (nhập tay)
- Loại giảm giá: theo % hoặc số tiền cố định, có mức giảm tối đa
- Rule chi tiết: số lượt sử dụng tối đa toàn mã, số lượt/user, áp dụng cho hạng vé/suất diễn cụ thể, khung thời gian hiệu lực
- Combo vé (mua nhiều vé cùng hạng được giảm giá theo bậc)
- Theo dõi hiệu quả từng mã: số lượt dùng, doanh thu mang lại

### 2.3. Real-time Analytics & Sales Operations

**Live Dashboard**
- Biểu đồ doanh thu real-time theo thời gian, theo kênh bán, theo hạng vé
- Tỷ lệ lấp đầy (Occupancy Rate) theo từng khu vực/hạng vé, heatmap sơ đồ ghế
- So sánh hiệu suất giữa các suất diễn
- Cảnh báo tồn kho thấp/sắp cháy vé

**Audience Data & Export**
- Danh sách đơn hàng và người mua: họ tên, SĐT, email, custom field (size áo, khảo sát...)
- Bộ lọc và tìm kiếm đơn hàng theo trạng thái, mã đơn, thời gian
- Xuất dữ liệu CSV/Excel/PDF phục vụ kế toán, CRM, gửi email marketing
- Xử lý yêu cầu hoàn vé/đổi vé từ người mua

### 2.4. Entry Control & Gate Check-in

- App soát vé riêng (Scanner/Crew App) đăng nhập bằng tài khoản Staff do BTC cấp, phân quyền theo cổng/khu vực
- Quét QR qua camera điện thoại hoặc máy quét mã vạch chuyên dụng (PDA)
- Chế độ Offline Check-in: cache dữ liệu vé xuống thiết bị, soát vé không cần mạng, tự động đồng bộ khi có kết nối trở lại, xử lý conflict khi nhiều máy soát cùng 1 vé lúc offline
- Cảnh báo gian lận: màn hình đỏ/âm thanh khi vé không hợp lệ, vé đã check-in trước đó (duplicate entry), vé sai suất diễn/ngày giờ
- Thống kê check-in real-time: số lượng đã vào cổng/tổng số vé bán ra
- Soát vé theo khu vực (chỉ cho phép vào đúng khu vực ghi trên vé)

---

## 3. PHÂN HỆ QUẢN TRỊ HỆ THỐNG (ADMIN PORTAL)

### 3.1. Merchant/Organizer KYC & Onboarding

- Upload & kiểm duyệt hồ sơ pháp lý: Đăng ký kinh doanh, CCCD người đại diện, giấy phép tổ chức biểu diễn (Sở VHTTDL)
- Quy trình duyệt hồ sơ nhiều bước, yêu cầu bổ sung nếu thiếu
- Ký hợp đồng điện tử giữa nền tảng và BTC
- Cấu hình hạn mức bán vé/doanh thu theo từng đối tác (risk-based limit)

### 3.2. Event Moderation & CMS Engine

**Duyệt sự kiện**
- Pipeline: BTC submit → Admin Review → Approve/Reject (kèm lý do)/Yêu cầu bổ sung thông tin
- Kiểm tra nội dung vi phạm, bản quyền hình ảnh, tính hợp lệ giấy phép
- Lịch sử thay đổi và log duyệt

**CMS Trang chủ**
- Cấu hình Banner Carousel, Featured Events, Hot Deals
- Ghim/sắp xếp thứ tự ưu tiên sự kiện theo hợp đồng truyền thông
- Quản lý trang tĩnh (Điều khoản, Chính sách, FAQ, Giới thiệu)
- Quản lý thông báo đẩy (Push Notification) và email marketing toàn hệ thống

### 3.3. Financial Settlement & Commission Engine (Đối soát & Tài chính)

- Cấu hình phí sàn mặc định hoặc riêng theo từng BTC (VD: 5% + 10.000đ/vé)
- Hệ thống đối soát: tự động tính tổng tiền thu hộ, trừ phí dịch vụ, phí cổng thanh toán (Gateway fee)
- Tạo bảng kê thanh toán (Payout Sheet) để kế toán duyệt và chuyển tiền về tài khoản ngân hàng BTC sau khi sự kiện kết thúc
- Đối soát chênh lệch giữa cổng thanh toán và hệ thống nội bộ (reconciliation report)
- Quản lý hóa đơn điện tử (nếu cần xuất VAT)
- Lịch sử giao dịch, báo cáo tài chính theo kỳ (tháng/quý)

### 3.4. System Risk Control & Fraud Prevention

- Chống Bot & Scalping: CAPTCHA (reCAPTCHA/Cloudflare Turnstile) tại bước đặt vé
- Rate Limiting theo IP/User ID/Device Fingerprint
- Blacklist IP/tài khoản nghi ngờ, phát hiện hành vi giữ vé hàng loạt tự động (behavioral detection)
- Giới hạn số lần thử thanh toán thất bại liên tiếp
- Quản lý Refund/Dispute: xử lý tra soát giao dịch lỗi, hoàn tiền khi sự kiện bị hủy/dời lịch, quy trình phê duyệt hoàn tiền nhiều cấp

### 3.5. System Operations & Audit

- Role-Based Access Control (RBAC): Super Admin, Content Manager, Finance Manager, Support Staff, Organizer, Staff soát vé — phân quyền chi tiết theo module/hành động
- Audit Logs: ghi lại toàn bộ thao tác quan trọng (sửa giá vé, duyệt rút tiền, đổi thông tin người mua...), có thể tra cứu theo user/thời gian/hành động
- Quản lý cấu hình hệ thống chung (system settings), theo dõi trạng thái dịch vụ (health check các module: search, payment, notification)
- Quản lý phiên đăng nhập, xác thực 2 lớp (2FA) cho tài khoản Admin

---

## 4. CÁC YÊU CẦU PHI CHỨC NĂNG (NON-FUNCTIONAL REQUIREMENTS)

| Nhóm | Yêu cầu |
|---|---|
| Hiệu năng | Chịu tải cao khi mở bán (traffic spike), hàng chục nghìn user truy cập cùng lúc vào 1 sự kiện hot |
| Bảo mật | Mã hóa dữ liệu nhạy cảm, chống SQL Injection/XSS, tuân thủ chuẩn PCI-DSS cho thanh toán |
| Khả dụng | Uptime cao (SLA 99.9%+), có cơ chế failover cho Redis/DB |
| Khả năng mở rộng | Bounded contexts rõ ràng; MVP có thể dùng modular monolith và chỉ tách service khi có nhu cầu scale/vận hành được đo lường |
| Đa nền tảng | Web responsive, App iOS/Android, App soát vé riêng cho BTC |
| Đa ngôn ngữ | Hỗ trợ tiếng Việt và tiếng Anh (mở rộng) |
| Tuân thủ pháp lý | Tuân thủ quy định về tổ chức biểu diễn, bảo vệ dữ liệu cá nhân (Nghị định 13/2023) |

---

*Tài liệu này có thể dùng làm cơ sở cho việc viết BRD/SRS chi tiết, thiết kế database, hoặc lập kế hoạch phát triển theo từng giai đoạn (MVP → Full features).*
