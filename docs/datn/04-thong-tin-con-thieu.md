# Tuần 1 — Thông tin còn thiếu và cần xác nhận

Danh sách những gì repo **không có**, phải do sinh viên / giảng viên / nhà trường cung cấp, hoặc phải chạy đo mới có.

## A. Thông tin cá nhân và học vụ

| # | Thông tin | Nơi dùng | Người cung cấp | Mức chặn |
|---:|---|---|---|---|
| 1 | Họ và tên sinh viên | Trang bìa, Tóm tắt, Bảng 1, Cam đoan | Sinh viên | **Chặn nộp** |
| 2 | Mã sinh viên, lớp, khóa, ngành | Trang bìa, Tóm tắt, Cam đoan | Sinh viên | **Chặn nộp** |
| 3 | Khoa | Trang bìa | Sinh viên | **Chặn nộp** |
| 4 | Họ tên giảng viên hướng dẫn | Trang bìa, Cam đoan | Khoa | **Chặn nộp** |
| 5 | Họ tên người phản biện | Trang nhận xét | Khoa | **Chặn nộp** |
| 6 | Logo trường | Trang bìa | Sinh viên | Nên có |
| 7 | Nội dung nhận xét GVHD / phản biện có chữ ký | 2 trang đầu | Giảng viên | **Chặn nộp** |
| 8 | Ngày nộp, địa điểm | Trang bìa | Khoa | **Chặn nộp** |

## B. Quy định của trường / khoa

Repo không có quy định trình bày của Trường Đại học Xây dựng Hà Nội. Cần xác nhận:

| # | Nội dung cần biết | Ảnh hưởng |
|---:|---|---|
| 1 | Mẫu bìa, mẫu trang nhiệm vụ, mẫu cam đoan chính thức | Thay 3 trang tiền đề hiện tại |
| 2 | Thứ tự bắt buộc của các trang đầu | Bản mẫu đang: Tóm tắt → Nhiệm vụ → Lời nói đầu → Cam đoan → Mục lục |
| 3 | Có bắt buộc "Lời nói đầu" riêng không | Bản mẫu đang trùng nội dung Chương I |
| 4 | Giới hạn số trang / số từ | Quyết định độ dài từng chương |
| 5 | Quy chuẩn trích dẫn (IEEE / APA / số) | Sửa toàn bộ mục Tài liệu tham khảo |
| 6 | Tối thiểu bao nhiêu tài liệu tham khảo, có cần tiếng Anh không | Bổ sung nguồn |
| 7 | Quy định về đạo văn / AI, có cần kê khai không | Có thể cần thêm mục |
| 8 | Định dạng: font, cỡ chữ, giãn dòng, lề, đánh số trang | Định dạng DOCX tuần 8 |
| 9 | Có yêu cầu "Nhiệm vụ ĐATN" do trường cấp không | Thay bảng tự tạo |
| 10 | Hạn nộp và lịch bảo vệ | Lùi lịch 8 tuần |

## C. Số liệu kiểm thử và hiệu năng

Repo **không có bằng chứng runtime tổng hợp**. Những gì đang có là các con số rời rạc trong `docs/reports/`, không phải một lần chạy đầy đủ.

| # | Cần | Tình trạng | Hướng xử lý |
|---:|---|---|---|
| 1 | Số test backend pass/fail mới nhất | Đếm được **1.383 test method** (1.322 `[Fact]` + 61 `[Theory]`) nhưng **không có kết quả chạy gần nhất** | Chạy `scripts/test.ps1` và ghi log |
| 2 | Số test frontend pass/fail | Đếm được **466 test** trong 54 file; `kien-truc-tong-the.md` ghi 464/464 ở đợt audit | Chạy `npm test` và ghi log |
| 3 | Kết quả load test | Có 2 script k6 (`inventory-holds.k6.js`, `admission-check-in.k6.js`) nhưng **không có báo cáo kết quả** | Chạy k6 hoặc ghi rõ "chưa thực hiện" |
| 4 | Số liệu latency p50/p95/p99 thực đo | `docs/requirements/non-functional.md` chỉ có **target thiết kế** | Ghi rõ là target, không phải kết quả đo |
| 5 | Tỷ lệ bao phủ test (coverage) | Không có | Không bắt buộc nếu trường không yêu cầu |
| 6 | Bằng chứng E2E PayPal sandbox | `mvp-scope.md` ghi **chưa chạy** | Ghi rõ hạn chế, hoặc chạy nếu có sandbox |
| 7 | Bằng chứng migration trên PostgreSQL thật | `kien-truc-tong-the.md:105` ghi **chưa áp dụng/rehearse trên production data** | Ghi rõ hạn chế |
| 8 | Ảnh chụp màn hình hệ thống | Không có | Sinh viên chụp |

## D. Ảnh giao diện

| # | Ảnh | Chức năng | Nguồn |
|---:|---|---|---|
| 1 | Trang chủ / danh mục sự kiện | Customer discovery | `production/frontend/src/home`, `src/catalog` |
| 2 | Chi tiết sự kiện + sơ đồ ghế | Chọn suất diễn, hạng vé | `src/catalog`, `src/map` |
| 3 | Chọn ghế / GA | Seat picker | `src/map`, `src/checkout` |
| 4 | Thanh toán | Chọn PayPal | `src/payment`, `src/checkout` |
| 5 | Vé của tôi + QR | Ticket wallet | `src/tickets` |
| 6 | Check-in scanner | Quét QR | `src/scanner` |
| 7 | Map Editor | Organizer vẽ sơ đồ | `src/map`, `src/createEvent` |
| 8 | Dashboard organizer | Doanh số, đơn | `src/organizer`, `src/admin` |

## E. Nội dung repo chưa xác minh được

Các điểm sau **không được khẳng định** trong báo cáo nếu chưa kiểm chứng thêm:

| # | Nội dung | Vấn đề |
|---:|---|---|
| 1 | VNPAY còn hoạt động không | `mvp-scope.md:10` — `Payment:Vnpay:Enabled=false`, hoãn. Code có thể còn nhưng không bật |
| 2 | SMS có gửi thật không | `COVERAGE.md:21` — `SmsService` **mô phỏng** qua Telegram hoặc log |
| 3 | Offline check-in đã production-ready chưa | Có code `OfflineCheckInServices` nhưng `mvp-scope.md:145` xếp Phase 2 |
| 4 | RabbitMQ có phải đường bắt buộc của mọi event | Không — outbox dispatcher chạy in-process (`kien-truc-tong-the.md:64`) |
| 5 | Có tích hợp Keycloak không | Không còn ở kiến trúc hiện tại; đã thay bằng ASP.NET Identity + OpenIddict (`ADR-011`) |
| 6 | Có triển khai production thật chưa | Không có bằng chứng; `kien-truc-tong-the.md:3` ghi "chưa phải bằng chứng runtime hoặc production-ready" |
| 7 | Số endpoint thật | **231 route** (`ENDPOINT-COVERAGE.csv`) vs **71 path** (`openapi.yaml`). Cần giải thích cả hai |
| 8 | NFR có đạt không | Chỉ có target thiết kế, chưa đo |

## F. Rủi ro và giả định

| Rủi ro | Ảnh hưởng | Giảm thiểu |
|---|---|---|
|_script `generate_datn_sample.py` hardcode `D:\ticketing-platform` | Chạy script sẽ ghi ra sai chỗ | Sửa thành đường dẫn tương đối theo repo |
| Class diagram chưa render PNG | Không kiểm tra được bố cục trước khi in | Render bằng draw.io CLI ở tuần 4 |
| Số liệu test không có lần chạy gần nhất | Mục 3.6 không có bằng chứng | Chạy `scripts/test.ps1` + `npm test`, lưu log |
| Quy định trường chưa có | Có thể phải trình bày lại toàn bộ | Hỏi khoa ở tuần 1 |
| Nội dung Lời nói đầu trùng Chương I | Trừ điểm trình bày | Bỏ Lời nói đầu hoặc rút gọn |

## G. Câu hỏi cần chốt trước tuần 2

1. **Quy định trình bày của khoa** — đã có file mẫu chính thức chưa?
2. **Nguồn của bản DOCX** — tiếp tục sửa trực tiếp trên `.docx` hay sửa script `generate_datn_sample.py` rồi sinh lại? (Xem mục H)
3. **Có được chạy test và screenshot hệ thống không**, hay chỉ viết mô tả?
4. **Hạn nộp** cụ thể là ngày nào, để gắn vào lịch 8 tuần?
5. **Tên đề tài** giữ nguyên "Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến" hay đổi?

## H. Quyết định kỹ thuật: sửa DOCX hay sửa script?

Hiện có hai đường, cần chọn trước tuần 5:

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. Sửa trực tiếp `.docx`** bằng python-docx | Nhanh cho từng thay đổi nội dung; thấy kết quả ngay | Script `generate_datn_sample.py` lỗi thời; khó tái lập; khó diff/commit |
| **B. Sửa `generate_datn_sample.py` rồi sinh lại** | Tái lập được; commit có ý nghĩa; nhất quán | Phải viết 1.018 dòng Python cho mỗi chương; chậm hơn khi sửa câu chữ |

**Đề xuất:** dùng **B** cho cấu trúc/bố cục và các thay đổi lớn, **A** cho tinh chỉnh câu chữ ở tuần 8. Ghi rõ quyết định vào `docs/datn/README.md`.