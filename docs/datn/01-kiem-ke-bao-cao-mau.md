# Tuần 1 — Kiểm kê báo cáo mẫu

Kiểm kê `docs/DATN-BaoCaoMau.docx` (bản mẫu) để xác định phạm vi sửa và danh sách nội dung phải bổ sung.

## 1. Thông tin file

| Thuộc tính | Giá trị |
|---|---|
| DOCX | `docs/DATN-BaoCaoMau.docx` — 54.602 byte |
| PDF | `docs/DATN-BaoCaoMau.pdf` — 320.192 byte |
| Nguồn sinh | `scripts/generate_datn_sample.py` — 1.018 dòng, python-docx |
| Lần cuối sửa trong git | commit `139dfb7` — `docs: add DATN sample report and business model catalog` |

## 2. Cấu trúc tài liệu

| Chỉ số | Số lượng |
|---|---:|
| Paragraph | 256 |
| Bảng | 14 |
| Section | 3 |
| Hình ảnh nhúng | **0** |
| Kiểu `Heading 1` | 13 |
| Kiểu `Heading 2` | 25 |
| Kiểu `Heading 3` | 13 |
| Kiểu `Caption` | 19 |

**Điểm quan trọng:** tài liệu **không có một hình ảnh nào**. 9 vị trí đang là dòng chữ `[Hình minh họa — chèn ảnh tại đây]`. Toàn bộ sơ đồ use case, class, sequence đã có trong repo nhưng chưa được nhúng.

## 3. Sơ đồ heading

```
Trang bìa (không dùng Heading)
NHẬN XÉT CỦA NGƯỜI HƯỚNG DẪN
NHẬN XÉT CỦA NGƯỜI PHẢN BIỆN
TÓM TẮT
NHIỆM VỤ ĐỒ ÁN TỐT NGHIỆP
LỜI NÓI ĐẦU
CAM ĐOAN
MỤC LỤC
CHƯƠNG I. MỞ ĐẦU
  1.1. Lý do chọn đề tài
  1.2. Mục tiêu nghiên cứu
    1.2.1. Mục tiêu tổng quát
    1.2.2. Mục tiêu cụ thể
  1.3. Đối tượng và phạm vi nghiên cứu
  1.4. Phương pháp nghiên cứu
  1.5. Bố cục báo cáo
CHƯƠNG II. CƠ SỞ LÝ THUYẾT VÀ PHÂN TÍCH YÊU CẦU
  2.1. Tổng quan về hệ thống bán vé trực tuyến
    2.1.1. Khái niệm và mô hình hoạt động
    2.1.2. Các thành phần chính
  2.2. Công nghệ sử dụng
    2.2.1. Backend  / 2.2.2. Frontend  / 2.2.3. Hạ tầng
  2.3. Phân tích yêu cầu chức năng
  2.4. Phân tích yêu cầu phi chức năng
  2.5. Mô hình nghiệp vụ và use case
  2.6. Kết luận chương II
CHƯƠNG III. THIẾT KẾ VÀ TRIỂN KHAI HỆ THỐNG
  3.1. Kiến trúc hệ thống
    3.1.1. Kiến trúc modular monolith
    3.1.2. Sơ đồ thành phần
    3.1.3. Luồng xử lý đặt vé
  3.2. Thiết kế cơ sở dữ liệu
    3.2.1. Mô hình dữ liệu tổng thể
    3.2.2. Các bảng chính
    3.2.3. Ràng buộc toàn vẹn
  3.3. Thiết kế API
  3.4. Thiết kế giao diện
  3.5. Bảo mật
  3.6. Kiểm thử và đánh giá
  3.7. Triển khai và vận hành
KẾT LUẬN VÀ HƯỚNG PHÁT TRIỂN
  Kết luận / Hạn chế / Hướng phát triển
TÀI LIỆU THAM KHẢO
PHỤ LỤC
  Phụ lục A. Danh mục API chính
  Phụ lục B. Hướng dẫn cài đặt nhanh
  Phụ lục C. Hình ảnh giao diện
  Phụ lục D. Nhật ký thực hiện ĐATN
```

## 4. Danh mục 14 bảng

| # | Tiêu đề / vị trí | Kích thước | Đánh giá |
|---:|---|---|---|
| 1 | Nhận xét GVHD — khối ký | 1×2 | Giữ, chờ ký |
| 2 | Nhận xét người phản biện — khối ký | 1×2 | Giữ, chờ ký |
| 3 | Bảng 1. Thông tin chung của đồ án | 7×4 | Cập nhật thông tin cá nhân |
| 4 | Bảng 2. Kế hoạch tiến độ dự kiến | 5×4 | Chỉ có 1 dòng dữ liệu mẫu |
| 5 | Nhiệm vụ ĐATN — khối ký | 1×2 | Giữ, chờ ký |
| 6 | Cam đoan — khối ký | 1×2 | Giữ, chờ ký |
| 7 | Bảng 2.1. Công nghệ chính | 12×3 | **Sai phiên bản .NET** |
| 8 | Bảng 2.2. Danh sách use case chính | 8×4 | Chỉ 7 use case, thiếu nhiều nhóm |
| 9 | Bảng 2.3. Yêu cầu phi chức năng | 7×3 | Chỉ 6 NFR, thiếu số liệu |
| 10 | Bảng 3.1. Các nhóm bảng chính | 11×3 | Cần đối chiếu schema |
| 11 | Bảng 3.2. Các nhóm API chính | 11×3 | Ghi "minh họa" — cần số thật |
| 12 | Bảng 3.3. Test case minh họa | 9×3 | Chỉ 8 case, không có kết quả |
| 13 | Bảng A.1. Danh mục API chính | 12×3 | Trùng Bảng 3.2 |
| 14 | Bảng D.1. Nhật ký thực hiện | 9×3 | Dữ liệu mẫu |

## 5. Placeholder và chỗ chờ bổ sung

### 5.1. Thông tin cá nhân (bắt buộc sinh viên điền)

| Vị trí | Nội dung hiện tại |
|---|---|
| Trang bìa | `KHOA …`, `Sinh viên: [Họ và tên]`, `[......]` × 9 |
| Tóm tắt | `[Họ và tên]`, `[......]` |
| Bảng 1 | `[......]` |
| Cam đoan | `[Họ và tên]`, `[......]` × 5 |
| Chữ ký | 3 khối `(Ký, ghi rõ họ tên)` |

### 5.2. Ghi chú dành cho người soạn thảo (phải xóa trước khi nộp)

| Vị trí | Nội dung |
|---|---|
| Dòng sau trang bìa | "Mẫu báo cáo — thay [...] bằng thông tin thực tế. Có thể chèn logo Trường tại vị trí này." |
| Mục mục lục | "Nhấp chuột phải > Update Field để cập nhật mục lục." + dòng ghi chú tương tự |
| Chương II | "Bảng dưới đây tóm tắt…" |
| 3.3 | "endpoint cụ thể cần đối chiếu với OpenAPI thực tế của dự án" |
| 3.6 | "số liệu thực tế cần được thay bằng kết quả chạy của sinh viên" |
| Phụ lục A | "endpoint cụ thể cần đối chiếu với OpenAPI thực tế" |
| Phụ lục C | "Sinh viên chèn các ảnh chụp màn hình thực tế của hệ thống tại đây." |
| Phụ lục D | "Sinh viên cập nhật lại bảng nhật ký theo đúng tiến độ thực tế…" |

### 5.3. Vị trí chờ ảnh (9 chỗ)

| Nhãn | Caption dự kiến |
|---|---|
| P147 | Hình 2.1. Sơ đồ use case tổng quan của hệ thống |
| P157 | Hình 3.1. Sơ đồ kiến trúc tổng thể |
| P170 | Hình 3.2. Mô hình thực thể liên kết (ERD) tổng quát |
| P194 | Hình 3.3. Giao diện chọn ghế |
| P196 | Hình 3.4. Giao diện thanh toán |
| P258 | Hình C.1. Trang chủ / danh mục sự kiện |
| P260 | Hình C.2. Chi tiết sự kiện và sơ đồ ghế |
| P262 | Hình C.3. Thanh toán |
| P264 | Hình C.4. Vé điện tử và mã QR |

## 6. Lỗi bố cục và cấu trúc phát hiện trong tuần 1

| # | Vấn đề | Mức độ | Hướng xử lý |
|---:|---|---|---|
| 1 | **Không có hình nào** — 9 chỗ chờ ảnh | Nghiêm trọng | Nhúng PNG từ `docs/diagrams/` |
| 2 | **Đánh số bảng không nhất quán**: `Bảng 1`, `Bảng 2` (phần đầu) rồi `Bảng 2.1`, `2.2`, `2.3`, `3.1`… | Trung bình | Thống nhất một hệ: đánh số theo chương hoặc liên tục |
| 3 | **`LỜI NÓI ĐẦU` trùng lặp Chương I** — cả hai đều có "Lý do chọn đề tài", "Mục tiêu", "Đối tượng và phạm vi", "Phương pháp", "Bố cục" | Nghiêm trọng | Bỏ Lời nói đầu, hoặc rút gọn thành 1 trang dẫn nhập |
| 4 | **Thứ tự tiền đề lạ**: Tóm tắt → Nhiệm vụ → Lời nói đầu → Cam đoan → Mục lục | Trung bình | Theo mẫu trường (cần xác nhận) |
| 5 | **Bảng 3.2 và Bảng A.1 trùng nội dung** | Thấp | Bỏ A.1 hoặc đổi A thành bảng chi tiết theo endpoint |
| 6 | **Bảng 2 (kế hoạch tiến độ) chỉ có 1 dòng dữ liệu** | Trung bình | Bổ sung đủ mốc hoặc bỏ bảng |
| 7 | **Mục lục là field chưa cập nhật**, không có số trang | Bắt buộc | Cập nhật ở tuần 8 |
| 8 | **Tài liệu tham khảo [1]–[10] là URL chung**, chưa trích dẫn nguồn học thuật | Trung bình | Bổ sung trích dẫn theo quy định trường |

## 7. Sai lệch sự thật phát hiện ngay trong tuần 1

Đây là các điểm đã xác minh được và chắc chắn phải sửa ở tuần 2. Chi tiết trong [ma trận nguồn](02-ma-tran-muc-bao-cao-nguon.md).

| # | Bản mẫu ghi | Thực tế trong repo | Bằng chứng |
|---:|---|---|---|
| 1 | Backend `.NET 9` | **`net10.0`** | `production/backend/src/**/*.csproj` |
| 2 | `React + TypeScript, Vite, React Router, Konva` | Đúng, nhưng thiếu **Tailwind 3** và **SignalR** | `production/frontend/package.json` |
| 3 | Thanh toán `VNPay/PayPal` như hai provider đang hoạt động | **PayPal là MVP; VNPAY `Enabled=false`, hoãn** | `docs/product/mvp-scope.md:10` |
| 4 | `frontend http://localhost:5173`, `health http://localhost:5080` | Docker: frontend **3000**, backend **5000**; 5173 chỉ là Vite dev | `production/docker-compose.yml` |
| 5 | "RabbitMQ (message broker)" như đường đi của mọi event | Outbox dispatcher chạy **in-process**; RabbitMQ là tích hợp riêng | `docs/00-tong-quan/kien-truc-tong-the.md:64` |
| 6 | 8–9 module | **10 module** trong `src/Modules` + Core/Infrastructure | `production/backend/src/Modules/` |
| 7 | NFR "API < 50 ms" | NFR chia theo từng operation, có p50/p95/p99; là **target thiết kế**, chưa đo | `docs/requirements/non-functional.md:32-40` |
| 8 | "Offline check-in" được mô tả như đã có | Có `OfflineCheckInServices` + Android scanner; nhưng `mvp-scope` xếp offline sync là Phase 2 | `docs/product/mvp-scope.md:145` |

## 8. Đánh giá bản mẫu

**Điểm mạnh**

- Bố cục chương đầy đủ, đúng dạng báo cáo 3 chương.
- Văn phong và thuật ngữ chuyên ngành phù hợp.
- Đã có 14 bảng, 19 caption — khung bảng biểu sẵn sàng.
- Nội dung chương I và II khá sát thực tế dự án.

**Điểm phải sửa**

- Không có hình ảnh.
- Nhiều chỗ ghi "minh họa" — không thể nộp ở trạng thái này.
- Một số khẳng định kỹ thuật sai (phiên bản, provider, cổng).
- Trùng lặp Lời nói đầu / Chương I.
- Thiếu số liệu kiểm thử và bằng chứng runtime.

**Kết luận tuần 1:** bản mẫu dùng được làm **khung bố cục**, không dùng được làm **nguồn sự thật**. Toàn bộ nội dung kỹ thuật phải được viết lại có căn cứ từ repo.