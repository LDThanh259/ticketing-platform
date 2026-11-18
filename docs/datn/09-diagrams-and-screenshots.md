# Giai đoạn 2 — Sơ đồ, ảnh giao diện và link demo

## 1. Kết quả

| Giai đoạn | Đầu ra | Trạng thái |
|---|---|---|
| 1. Xác nhận link và môi trường | Ghi rõ "link public đang chờ cấp", mô tả môi trường local | ✅ |
| 2. Khởi động Compose + chụp ảnh | 4 ảnh từ stack chạy thật, lưu `docs/datn/screenshots/` | ✅ |
| 3. Use case diagram | `Hình 2.1` từ `uc-full-he-thong-v1.png` | ✅ |
| 4. Class diagram | `Hình 3.2` + file `.drawio` nguồn | ✅ |
| 5. Sequence diagram | `Hình 3.3` từ `seq-UC11-05.png` | ✅ |
| 6. ERD | `Hình 3.4` + file `.drawio` nguồn | ✅ |
| 7. Rà soát, xuất PDF | DOCX + PDF 33 trang (10 ảnh) | ✅ |
| 8. Tích hợp catalog + đặc tả UC (GĐ 9) | Chương IV: 29 UC, 9 use case diagram nhóm + 29 sequence, 237 trang | ✅ |

## 2. Bốn loại sơ đồ trong báo cáo

| Hình | Loại | Nguồn | File .drawio |
|---|---|---|---|
| 2.1 | Use case | `docs/diagrams/usecase/uc-full-he-thong-v1.png` | `uc-full-he-thong.drawio` |
| 3.2 | Class | `docs/datn/diagrams/class-overview.drawio` | cùng tên |
| 3.3 | Sequence | `docs/diagrams/sequence/by-usecase/seq-UC11-05.png` | `seq-UC11-05.drawio` |
| 3.4 | ERD | `docs/datn/diagrams/erd-overview.drawio` | cùng tên |

### 2.1. Class và ERD phải dựng mới, không dùng trực tiếp được

`docs/diagrams/class/` có 16 file nhưng **mỗi page chỉ chứa một lớp** (2950×1890, 40–60 member).
In ở khổ A4 (16,5 cm) thì chữ còn khoảng 1,3 pt — không đọc được. Vì vậy:

- Dựng `class-overview.drawio` (20 lớp nghiệp vụ, 18 quan hệ) từ
  `class-00`, `class-02`, `class-05`, `class-06`, `class-07`, `class-08`.
- Dựng `erd-overview.drawio` (11 nhóm bảng) từ `schema-du-lieu-production.md`,
  `hop-dong-chung.md` và migration thực tế.
- Cả hai đều là file `.drawio` chỉnh sửa được, không phải ảnh raster hóa.

### 2.2. draw.io CLI không dùng được

`F:\Apps\draw.io\draw.io.exe` **crash** với mọi tổ hợp cờ:

```
draw.io.exe -x -f png -b white --no-sandbox --disable-gpu -o out.png in.drawio
→ exit -36861, crashpad "not connected", không sinh file
```

Giải pháp thay thế: `scripts/render_drawio.py` — đọc trực tiếp XML không nén của `.drawio`
(`mxGraphModel` → `mxCell`/`mxGeometry`) và vẽ lại bằng matplotlib. Hỗ trợ:
hình chữ nhật, bo góc, ellipse, rhombus, swimlane; nét đứt; mũi tên có hướng;
nhãn trên cạnh; nội suy toạ độ cha–con cho container; đọc `fillColor`/`strokeColor`/`fontSize`.

Giới hạn: chưa hỗ trợ `edgeStyle=orthogonalEdgeStyle` (đang vẽ đường thẳng nối tâm 2 hộp)
và chưa xuống dòng tự động theo bề rộng hộp.

### 2.3. Tách trang use case theo nhóm cho từng đặc tả

`uc-full-he-thong.drawio` có 42 trang. Để mỗi file đặc tả có đúng sơ đồ use case của nhóm mình,
đã render riêng 9 trang bằng `scripts/render_drawio.py` (2200×1500):

| File PNG | Trang nguồn trong `uc-full-he-thong.drawio` | Nhóm |
|---|---|---|
| `docs/datn/usecases/uc-07-1-kham-pha-su-kien.png` | `07.1 · Khám phá sự kiện và chọn vé` (trang 12/42) | 07 |
| `docs/datn/usecases/uc-08-1-quan-ly-su-kien.png` | `08.1 · Quản lý và duyệt sự kiện` (trang 13/42) | 08 |
| `docs/datn/usecases/uc-09-1-dia-diem-so-do-ghe.png` | `09.1 · Quản lý địa điểm và sơ đồ ghế` (trang 15/42) | 09 |
| `docs/datn/usecases/uc-10-1-suat-dien-hang-ve.png` | `10.1 · Quản lý suất diễn và hạng vé` (trang 16/42) | 10 |
| `docs/datn/usecases/uc-11-1-giu-chon-dat-don.png` | `11.1 · Giữ chỗ và đặt đơn` (trang 17/42) | 11 |
| `docs/datn/usecases/uc-12-1-thanh-toan-paypal.png` | `12.1 · Thanh toán và xác nhận từ cổng` (trang 18/42) | 12 |
| `docs/datn/usecases/uc-13-1-xem-ve-qr.png` | `13.1 · Xem và phát hành vé QR` (trang 19/42) | 13 |
| `docs/datn/usecases/uc-14-1-van-hanh-cong.png` | `14.1 · Vận hành cổng và phân công soát vé` (trang 20/42) | 14 |
| `docs/datn/usecases/uc-15-1-soat-ve-truc-tuyen.png` | `15.1 · Soát vé trực tuyến, ngoại tuyến và Android` (trang 21/42) | 15 |

### 2.4. Đối chiếu sequence với UC ID/tên

Đã đọc trực tiếp text trong 29 file `docs/diagrams/sequence/by-usecase/seq-*.drawio` (nhóm 07–15). Tiêu đề
bên trong khớp 100% với UC ID và tên trong `10-core-usecase-catalog.md`:

| UC | Tiêu đề trong sequence | Khớp |
|---|---|---|
| UC07-01 | `SEQ-UC07-01 · Tìm kiếm, lọc và duyệt danh sách sự kiện` | ✅ |
| UC07-02 | `SEQ-UC07-02 · Xem chi tiết sự kiện công khai` | ✅ |
| UC07-03 | `SEQ-UC07-03 · Xem sơ đồ ghế của suất diễn` | ✅ |
| UC07-05 | `SEQ-UC07-05 · Xem sức chứa / trạng thái ghế hiện tại` | ✅ |
| UC07-08 | `SEQ-UC07-08 · Chọn suất diễn để mua vé` | ✅ |
| UC07-09 | `SEQ-UC07-09 · Chọn ghế hoặc số lượng vé không đánh số` | ✅ |
| UC08-05 | `SEQ-UC08-05 · Tạo sự kiện nháp` | ✅ |
| UC08-07 | `SEQ-UC08-07 · Gửi duyệt / công bố sự kiện theo cấu hình` | ✅ |
| UC08-08 | `SEQ-UC08-08 · Duyệt hoặc từ chối sự kiện` | ✅ |
| UC09-01 | `SEQ-UC09-01 · Tạo địa điểm tổ chức` | ✅ |
| UC09-06 | `SEQ-UC09-06 · Thiết kế và lưu khu vực, hàng, ghế, ảnh nền` | ✅ |
| UC09-07 | `SEQ-UC09-07 · Tạo phiên bản snapshot của sơ đồ` | ✅ |
| UC10-01 | `SEQ-UC10-01 · Tạo suất diễn` | ✅ |
| UC10-03 | `SEQ-UC10-03 · Gán phiên bản sơ đồ cho suất diễn` | ✅ |
| UC10-04 | `SEQ-UC10-04 · Tạo hạng vé` | ✅ |
| UC11-01 | `SEQ-UC11-01 · Giữ chỗ ghế / vé GA` | ✅ |
| UC11-03 | `SEQ-UC11-03 · Xem báo giá, phí và tổng tiền máy chủ` | ✅ |
| UC11-05 | `SEQ-UC11-05 · Tạo đơn mua vé từ giữ chỗ` | ✅ |
| UC11-08 | `SEQ-UC11-08 · Xem trạng thái / chi tiết đơn mua vé` | ✅ |
| UC11-10 | `SEQ-UC11-10 · Nhập thông tin người mua và chấp thuận điều khoản` | ✅ |
| UC12-03 | `SEQ-UC12-03 · Tạo checkout PayPal` | ✅ |
| UC12-04 | `SEQ-UC12-04 · Yêu cầu capture giao dịch PayPal` | ✅ |
| UC12-05 | `SEQ-UC12-05 · Tiếp nhận và xác minh webhook PayPal` | ✅ |
| UC12-06 | `SEQ-UC12-06 · Xem kết quả trở về từ cổng và trạng thái máy chủ` | ✅ |
| UC13-01 | `SEQ-UC13-01 · Xem ví vé và chi tiết vé đã mua` | ✅ |
| UC13-02 | `SEQ-UC13-02 · Xem mã QR của vé thuộc sở hữu` | ✅ |
| UC14-02 | `SEQ-UC14-02 · Phân công nhân viên cho suất và cổng` | ✅ |
| UC14-05 | `SEQ-UC14-05 · Tạo cổng soát vé` | ✅ |
| UC15-01 | `SEQ-UC15-01 · Quét QR và ghi nhận check-in trực tuyến` | ✅ |

## 3. Ảnh giao diện chụp từ Docker Compose

### 3.1. Môi trường

| Thành phần | Giá trị |
|---|---|
| Stack | `docker compose -f production/docker-compose.yml up -d --build` |
| Frontend | http://localhost:3000 (nginx 1.27-alpine) |
| API | http://localhost:5000 — `/health/ready` trả `200 {"status":"ready"}` |
| PostgreSQL | 16-alpine, container `ticketing-postgres`, DB `ticketing_dev` |
| Tài khoản demo | tạo qua `POST /api/v1/account/register`, xác nhận email bằng SQL (chỉ môi trường local) |
| Trình duyệt | Chrome 157 headless + CDP, cửa sổ 1440×1000, deviceScaleFactor 2 |

### 3.2. Danh sách ảnh

| File | Nội dung | URL |
|---|---|---|
| `datn-01-home.png` | Trang chủ | `/` |
| `datn-02-catalog.png` | Danh mục sự kiện | `/catalog` |
| `datn-03-event-detail.png` | Chi tiết sự kiện Đêm Mộc | `/event/c1100000-0000-0000-0000-000000000001` |
| `datn-04-booking-seat.png` | Chọn ghế trên sơ đồ (sau khi chọn Khán đài A) | `/event/c1100000-0000-0000-0000-000000000001/booking` |
| `datn-05-event-usd.png` | Chi tiết sự kiện USD (Ngày Hội Công Nghệ Mở) | `/event/c1100000-0000-0000-0000-000000000002` |
| `datn-06-tickets.png` | Ví vé của customer demo | `/account/tickets` |
| `datn-07-ticket-qr.png` | QR vé đã phát hành | `/account/tickets/{ticketId}/qr` |
| `datn-08-paypal-sandbox.png` | Màn hình đăng nhập/tiếp tục PayPal sandbox (chưa approve) | approval URL của attempt |
| `datn-09-scanner.png` | Màn hình quét của staff demo | `/scanner` |

Dataset demo mới được mô tả trong [11-demo-data-plan.md](11-demo-data-plan.md). Ba event mới dùng IDs `c1100000-...`; show 1 có 82 inventory units, show 2 có 72 units và cả ba show có GA bucket. Public map API đã trả đúng sections và seat count cho cả ba show. **Cả 9 ảnh đã được chụp lại từ dataset mới** bằng `scripts/capture_datn_demo.mjs` (Playwright, 1440×1000, `fullPage`) — không còn ảnh cũ tham chiếu event `0f571530-...`.

### 3.3. Trạng thái từng màn hình

| Màn hình | Trạng thái | Ghi chú |
|---|---|---|
| Trang chủ / danh mục / chi tiết / chọn ghế | ✅ Đã chụp | Banner và giá đọc từ dataset mới; sơ đồ ghế vẽ trên canvas sau khi chọn khu vực |
| Thanh toán (C.3) | ⚠️ Đã chụp màn hình sandbox, **chưa** có capture | Attempt thật trên sandbox (`6JX37400FF627902F`) ban đầu `Pending`; sau đó local simulate webhook đưa attempt sang `Paid`. Không có buyer approve/capture thật; không dùng đơn VND cho PayPal |
| Vé điện tử / QR (C.4) | ✅ Đã chụp | Order chuyển `Paid` qua **webhook mô phỏng local** → 3 vé `Issued`; QR là token ES256 |
| Check-in | ✅ Đã chụp `/scanner` + có kết quả API | `200 result=accepted` (ghế A-10); quét lại `409 TICKET_ALREADY_USED` |
| Trang quản trị | ❌ Chưa chụp | Tài khoản demo là user thường/staff, chưa có role admin |

**Đã thử trong lần chạy này** (không còn là phỏng đoán):

| Bước | Kết quả |
|---|---|
| Seed + upload MinIO | ✅ `media_assets.StorageProvider = MinIO`, 6 SVG lên bucket `ticketing-media` |
| Banner/ảnh nền qua API | ✅ `302` → presigned MinIO → `200 image/svg+xml` (873/829/853/1303 B) |
| Fee policy USD | ❌ v2 chặn `FEE_EXCEEDS_TICKET_SUBTOTAL` → ✅ v3 (`demo-fee-policy.ps1`) cho quote USD 19.00 |
| Giữ chỗ 1 ghế VIP + 2 GA (VND) | ✅ `holdId`, `buyerTotalMinor = 2.100.000`, đơn `PendingPayment` |
| Giữ chỗ 1 ghế EarlyBird + 2 GA (USD) | ✅ `holdId`, `buyerTotalMinor = 1900`, đơn `PendingPayment` |
| PayPal attempt (USD) | ✅ tạo bằng provider sandbox, có approval URL; ❌ buyer chưa approve/capture. Sau đó chính attempt được settle bằng local simulator (không phải xác nhận PayPal) |
| Settle → Paid → vé | ✅ qua webhook mô phỏng (có nhãn), 3 vé `Issued` |
| Check-in | ✅ `200 accepted`; quét lại `409 TICKET_ALREADY_USED` |

Dataset USD đã được thêm qua seed local với show/ticket/map/inventory; các bước payment, phát hành ticket/QR và check-in đã chạy qua nghiệp vụ thật ở mức local (settle bằng webhook mô phỏng, **không** phải capture PayPal). Xem [12-demo-flow.md](12-demo-flow.md) và [13-demo-capture.md](13-demo-capture.md).

## 4. Link demo

Không tìm thấy URL public nào trong repo. Kết quả grep các mẫu
`https?://<domain>/(app|dev|com|io|net|org|vn)` chỉ ra:
ngrok (ví dụ webhook trong tài liệu), `example.com` (placeholder), và link tài liệu nhà cung cấp.

Báo cáo ghi rõ:

- Mục 3.7: *"Truy cập: hệ thống hiện chạy local qua Docker Compose tại http://localhost:3000; link public đang chờ cấp."*
- Phụ lục B: *"Link public của hệ thống đang chờ cấp; ở thời điểm viết báo cáo, hệ thống mới chạy ở môi trường local."*

## 5. Còn lại

- [x] Xuất PDF từ DOCX — `docs/DATN-BaoCaoMau.pdf`, 33 trang, 10 ảnh
- [ ] Cấp URL public → chèn vào mục 3.7, Phụ lục B và phần đầu báo cáo
- [x] Tạo customer/staff demo, chạy hold → order → settle → vé/QR → check-in, chụp lại 9 ảnh `datn-01…09`
- [ ] Chạy PayPal sandbox có **buyer approve thật** (cần sandbox buyer account) → chụp capture, webhook đã xác minh
- [ ] Cập nhật TOC trong Word (`Update Field`) sau khi mở DOCX

## 6. Lệnh tái lập

```powershell
# 1. Dựng lại 2 file .drawio
python scripts\generate_datn_diagrams.py

# 2. Render sang PNG
python scripts\render_drawio.py docs\datn\diagrams\class-overview.drawio docs\datn\figures\fig-class-overview.png
python scripts\render_drawio.py docs\datn\diagrams\erd-overview.drawio   docs\datn\figures\fig-erd-overview.png

# 3. Chạy stack
docker compose -f production/docker-compose.yml up -d --build
docker compose -f production/docker-compose.yml ps

# 4. Chụp ảnh (Playwright tự đăng nhập bằng UI; không cần export cookie)
$dir = "$env:TEMP\pwcap"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
Push-Location $dir; npm init -y | Out-Null; npm i playwright@1.49.1 | Out-Null; npx playwright install chromium | Out-Null; Pop-Location
$env:PLAYWRIGHT_MODULE = "$dir\node_modules\playwright\index.mjs"
node scripts\capture_datn_demo.mjs

# 5. Sinh DOCX (gồm Chương IV — 29 UC đặc tả + 38 hình)
python scripts\generate_datn_sample.py

# 6. Xuất PDF (Word COM, cập nhật TOC + danh mục hình/bảng)
powershell -ExecutionPolicy Bypass -File scripts\export_datn_pdf.ps1
```

## 7. Bố cục chương đặc tả use case trong DOCX

Chương IV ("ĐẶC TẢ USE CASE CHI TIẾT") được sinh tự động từ 7 file Markdown trong
`docs/datn/usecases/` và catalog `docs/datn/10-core-usecase-catalog.md`.

| Thành phần | Bố cục |
|---|---|
| Mục lục | Trường `TOC \o "1-3"` — vào tới cấp use case (29 mục UC) |
| Danh mục hình | Trường `TOC \t "CaptionHinh,1"` — 50 hình (38 hình chương IV) |
| Danh mục bảng | Trường `TOC \t "Caption,1"` — 39 bảng (29 bảng đặc tả UC) |
| Sơ đồ use case nhóm | Trang **ngang** riêng, 1 hình + chú thích + mô tả + nguồn |
| Sequence diagram | Trang **ngang** riêng, 1 hình + chú thích + mô tả + nguồn |
| Văn bản đặc tả | Trang **dọc**, chạy tiếp giữa các hình |

Mỗi hình có **mô tả** (một câu, đặt dưới chú thích) và **alt text** (`descr` trong
`docPr`, phục vụ screen reader). Mô tả không viết tay mà sinh từ chính nguồn `.drawio`:
số thông điệp lấy từ các ô `edge="1"`, danh sách lifeline lấy từ các ô `lane-*`, nên
con số luôn khớp với sơ đồ. Ví dụ `UC15-01`: 139 thông điệp trên 19 lifeline.

Tổng: 48 hình trong báo cáo đều có alt text; 38 hình chương IV đều có dòng “Mô tả:”.

Cơ chế: mỗi hình mở một `section` mới với `WD_ORIENT.LANDSCAPE` (297×210 mm, lề
1.8/1.6/1.5 cm) rồi mở lại `section` dọc; section break tạo ngắt trang trước và sau
hình. Số trang được giữ liên tục vì `w:pgNumType/@start` bị xoá trên các section mới.

Kích thước ảnh khi in: use case diagram 3300×2250 px, sequence 4446–4536×3000 px,
hiển thị rộng 20–25 cm ⇒ 400–550 DPI trên bản DOCX gốc.
