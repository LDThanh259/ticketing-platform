# Tuần 1 — Danh mục diagram và đề xuất đưa vào báo cáo

Kiểm kê toàn bộ `docs/diagrams/` để chọn sơ đồ cho báo cáo.

## 1. Tổng quan

| Nhóm | Thư mục | `.drawio` | `.png` | Ghi chú |
|---|---|---:|---:|---|
| Use case | `docs/diagrams/usecase/` | 6 | 12 | Có bản v1 đã render |
| Sequence | `docs/diagrams/sequence/by-usecase/` | 284 | 284 | 1-1 với use case |
| Class | `docs/diagrams/class/` | 16 | **0** | Chưa render ảnh |
| **Tổng** | | **306** | **296** | |

Không có file `.drawio` nào nằm ngoài `docs/diagrams/`.

## 2. Use case diagram (6 file)

| File | Nội dung | PNG | Dùng cho |
|---|---|---|---|
| `uc-00-tong-quan.drawio` | Tổng quan 5 nhóm actor, 4 use case chính | `uc-00-tong-quan-v1.png` | **Hình 2.1** (đủ nhỏ để in A4) |
| `uc-01-mua-ve.drawio` | Mua vé: discovery → hold → order → payment → ticket | `uc-01-mua-ve-v1.png` | Hình minh họa luồng mua vé |
| `uc-02-quan-ly-su-kien.drawio` | Quản lý sự kiện, duyệt, publish | `uc-02-quan-ly-su-kien-v1.png` | Hình minh họa phân hệ organizer |
| `uc-03-soat-ve.drawio` | Soát vé, check-in, phân công cổng | `uc-03-soat-ve-v1.png` | Hình minh họa phân hệ check-in |
| `uc-04-quan-tri-tai-chinh.drawio` | Đối soát, ngoại lệ, hoàn tiền | `uc-04-quan-tri-tai-chinh-v1.png` | Hình minh họa phân hệ tài chính |
| `uc-full-he-thong.drawio` | **28 tab / 42 page / 284 use case** — bản đầy đủ nhất | `uc-full-he-thong-v1.png` (chỉ trang tổng quan) | Không in trực tiếp; dùng tra cứu |

**Số liệu đối chiếu:** 284 use case, 28 nhóm, 231 route riêng biệt (`COVERAGE.md:8-9`).

**Tài liệu kèm theo:**

| File | Nội dung |
|---|---|
| `TRACEABILITY.md` | 284 use case → endpoint/UI/handler + dòng source, actor, điều kiện (127 KB) |
| `ENDPOINT-COVERAGE.csv` | 231 route → use case, module, trang (43 KB) |
| `WORKER-COVERAGE.csv` | BackgroundService/consumer → use case hoặc lý do legacy |
| `COVERAGE.md` | Phương pháp, giới hạn, các trang placeholder |
| `UC11-05-spec.md` / `.docx` | Đặc tả chi tiết một use case mẫu |
| `USE-CASE-REPORT.docx` | Báo cáo use case |

## 3. Class diagram (16 file)

| File | Phạm vi | Kiểu/module | Page |
|---|---|---:|---:|
| `class-00-tong-quan-nghiep-vu.drawio` | Tổng quan lớp nghiệp vụ chính | — | — |
| `class-01-identity.drawio` | Tài khoản, đăng nhập, MFA, phiên BFF/OpenIddict, tổ chức, RBAC, permission, audit | 208 | 54 |
| `class-02-catalog.drawio` | Tìm kiếm, địa điểm, sự kiện, danh mục, suất diễn, hạng vé, duyệt/hủy | 95 | 29 |
| `class-03-mapdefinition.drawio` | Biên tập sơ đồ, khu vực, hàng, ghế, ảnh nền, revision, snapshot | 23 | 7 |
| `class-04-inventory.drawio` | Tồn kho ghế/GA, giữ chỗ, trả chỗ, bán, snapshot, expiry, SignalR | 40 | 11 |
| `class-05-booking.drawio` | Hold, đơn hàng, người mua, giá/phí, consent, idempotency | 114 | 28 |
| `class-06-payment.drawio` | VNPAY/PayPal, attempts, capture, webhook/IPN, settlement, refund | 53 | 17 |
| `class-07-ticketing.drawio` | Phát hành vé qua RabbitMQ, inbox, ví vé, ký/đọc QR, thu hồi | 59 | 15 |
| `class-08-admission.drawio` | Cổng, phân công, kiểm tra QR, check-in online/offline, đồng bộ | 74 | 18 |
| `class-09-media.drawio` | Upload/chunk, ảnh/video, variant, storage local/MinIO, cleanup | 67 | 20 |
| `class-10-notification.drawio` | Template/version, Brevo, tùy chọn, thiết bị, lịch gửi, retry | 130 | 34 |
| `class-11-api.drawio` | Host/composition, API vận hành đơn, báo cáo BTC, phí, payout, health | 58 | 16 |
| `class-12-core.drawio` | Contracts liên module, DTO, abstraction, mã lỗi, tiền | 87 | 19 |
| `class-13-infrastructure.drawio` | PostgreSQL/UoW, outbox/inbox, RabbitMQ, Redis, middleware | 72 | 19 |
| `class-15-frontend.drawio` | Class/interface/type alias và module React/TypeScript | 638 | 223 |
| `class-16-android.drawio` | WebView scanner: origin, camera permission, vòng đời Activity | 3 | 1 |

**Lưu ý:** không có `class-14-*.drawio` (đánh số nhảy từ 13 sang 15).

**Số liệu đối chiếu:** 535 file C#, 1.081 khai báo → 1.080 kiểu, 6.961 member; 226 file TS/TSX, 638 kiểu, 2.607 member (`class/README.md:7-9`).

## 4. Sequence diagram (284 file)

Mỗi use case có đúng một file `seq-UCxx-yy.drawio` + `.png`, đặt trong `docs/diagrams/sequence/by-usecase/`.

| Nhóm UC | Số file | Nhóm UC | Số file | Nhóm UC | Số file |
|---|---:|---|---:|---|---:|
| UC01 | 8 | UC11 | 10 | UC21 | 15 |
| UC02 | 14 | UC12 | 6 | UC22 | 11 |
| UC03 | 11 | UC13 | 2 | UC23 | 8 |
| UC04 | 15 | UC14 | 9 | UC24 | 9 |
| UC05 | 7 | UC15 | 11 | UC25 | 12 |
| UC06 | 15 | UC16 | 5 | UC26 | 25 |
| UC07 | 10 | UC17 | 9 | UC27 | 11 |
| UC08 | 11 | UC18 | 5 | UC28 | 16 |
| UC09 | 7 | UC19 | 7 | | |
| UC10 | 6 | UC20 | 9 | **Tổng** | **284** |

Ngoài ra còn `docs/diagrams/sequence/by-usecase/UC11-01-SPEC.md` (đặc tả mẫu).

## 5. Chất lượng và độ tin cậy

| Nhóm | Mức độ tin cậy | Cảnh báo |
|---|---|---|
| Use case | **Cao** | Đã đối chiếu 231 route bằng Roslyn; đã render PNG và kiểm tra bằng mắt (`COVERAGE.md:32-36`) |
| Sequence | **Cao** | 284/284 có PNG; mỗi use case truy được về source |
| Class | **Trung bình** | **Chưa có PNG, chưa kiểm tra render bằng mắt** — `draw.io CLI` chưa có trên máy (`class/README.md:55`) |

**Nguyên tắc khi dùng class diagram:** chỉ xuất page cần thiết, zoom 200%, nền trắng; không nhồi cả module vào một ảnh A4. Trước khi đưa vào báo cáo phải render và kiểm tra bố cục.

## 6. Đề xuất sơ đồ đưa vào báo cáo

| Hình | Nội dung | Nguồn | Hành động |
|---|---|---|---|
| **2.1** | Sơ đồ use case tổng quan | `uc-00-tong-quan-v1.png` | Dùng trực tiếp ✅ |
| **3.1** | Sơ đồ kiến trúc tổng thể | Chưa có file chuyên dụng; có mermaid trong `kien-truc-tong-the.md:29-62` | **Cần tạo mới** 🟡 |
| **3.2** | ERD tổng quát | 11 module có `erDiagram` trong `docs/api-audit/modules/**.md` | **Cần tổng hợp thành 1 sơ đồ** 🟡 |
| **3.3** | Luồng xử lý đặt vé (sequence) | `seq-UC11-05-*.png`, `seq-UC11-01-*.png` | Dùng trực tiếp ✅ |
| **3.4** | Sơ đồ class một module tiêu biểu | `class-05-booking.drawio` (hoặc `class-11-api`) | **Cần render PNG** 🟡 |
| **3.5** | Sơ đồ triển khai (deployment) | `production/docker-compose.yml` | **Cần tạo mới** 🟡 |
| **3.6** | Giao diện chọn ghế | Chụp từ `production/frontend` | 🔴 Sinh viên chụp |
| **3.7** | Giao diện thanh toán | Chụp từ `production/frontend` | 🔴 Sinh viên chụp |
| **C.1–C.4** | Ảnh giao diện phụ lục | Chụp màn hình | 🔴 Sinh viên chụp |

## 7. Sơ đồ còn thiếu

| Thiếu | Vì sao cần | Đề xuất |
|---|---|---|
| Sơ đồ kiến trúc tổng thể (component diagram) | Báo cáo bắt buộc có; hiện chỉ có mermaid trong tài liệu | Vẽ mới trong draw.io: Browser → Nginx → API → Modules → PostgreSQL/RabbitMQ/Redis/MinIO → Provider |
| ERD tổng thể | 11 DbContext rời rạc, chưa có bức tranh chung | Tổng hợp từ `docs/api-audit/modules/**.md` thành 1 sơ đồ + bảng chú giải |
| Sơ đồ triển khai (deployment) | Chương III mục 3.7 | Vẽ từ `docker-compose.yml`: host ports, volume, network |
| Sơ đồ package/module | Thể hiện ranh giới 10 module | Có thể dùng `class-00-tong-quan-nghiep-vu.drawio` |

## 8. Việc phải làm ở tuần 3 và 4

**Tuần 3 — use case:** xác nhận 6 sơ đồ usecase còn đúng với source, chọn `uc-00` cho Hình 2.1, ghi nhận sai lệch (nếu có) giữa `TRACEABILITY.md` và code hiện tại.

**Tuần 4 — sequence/class:** chọn 2–3 sequence tiêu biểu cho luồng đặt vé và check-in; render PNG cho 1–2 class diagram; ghi nhận các class diagram không dùng được vì thiếu render.