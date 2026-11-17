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
| 7. Rà soát, xuất PDF | DOCX đã cập nhật; **PDF chưa xuất được** | 🟡 |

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
| `datn-03-event-detail.png` | Chi tiết sự kiện | `/event/0f571530-...` |
| `datn-04-booking-seat.png` | Chọn ghế trên sơ đồ | `/event/0f571530-.../booking` |

Sự kiện dùng để chụp là sự kiện có **356 ghế Available**; các sự kiện seed sẵn
(`c1000000-...`) có show **không có bản ghi `inventory_units`** nên sơ đồ ghế báo
"Không tải được tồn vé" — đã kiểm tra và loại khỏi bộ ảnh.

### 3.3. Chưa chụp được

| Màn hình | Lý do |
|---|---|
| Thanh toán | Chưa cấu hình PayPal sandbox (không có client id/secret trong `.env`) |
| Vé điện tử / QR | Cần một đơn đã thanh toán; chưa có giao dịch thật |
| Check-in | Cần vé hợp lệ ở trạng thái đã phát hành |
| Trang quản trị | Tài khoản demo là user thường, chưa có role admin |

## 4. Link demo

Không tìm thấy URL public nào trong repo. Kết quả grep các mẫu
`https?://<domain>/(app|dev|com|io|net|org|vn)` chỉ ra:
ngrok (ví dụ webhook trong tài liệu), `example.com` (placeholder), và link tài liệu nhà cung cấp.

Báo cáo ghi rõ:

- Mục 3.7: *"Truy cập: hệ thống hiện chạy local qua Docker Compose tại http://localhost:3000; link public đang chờ cấp."*
- Phụ lục B: *"Link public của hệ thống đang chờ cấp; ở thời điểm viết báo cáo, hệ thống mới chạy ở môi trường local."*

## 5. Còn lại

- [ ] Cấp URL public → chèn vào mục 3.7, Phụ lục B và phần đầu báo cáo
- [ ] Cấu hình PayPal sandbox → chụp màn hình thanh toán, vé/QR, check-in
- [ ] Xuất PDF từ DOCX (Word COM bị treo trong session không tương tác)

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

# 4. Chụp ảnh (cần cookie đăng nhập ở .tmp/datn-cookies.json)
python scripts\capture_datn_screenshots.py .tmp\datn-targets.json

# 5. Sinh DOCX
python scripts\generate_datn_sample.py