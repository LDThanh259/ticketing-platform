# Tuần 4 — Rà soát sequence và class diagram

Kiểm tra 284 sơ đồ sequence và 16 sơ đồ class trước khi chọn hình cho báo cáo.

## 1. Phương pháp

| Bước | Cách làm |
|---|---|
| 1 | Parse XML toàn bộ 284 file `seq-UCxx-yy.drawio` và 16 file `class-*.drawio` |
| 2 | Đếm page, cell, kiểm tra nhãn có mã UC |
| 3 | Kiểm tra file PNG tương ứng và kích thước ảnh |
| 4 | Đọc mẫu 2 sequence + `class-00` để đánh giá nội dung |
| 5 | Lập ma trận `diagram → chương → source` |

## 2. Sequence diagram (284 file)

| Chỉ số | Giá trị |
|---|---:|
| Số file `.drawio` | **284** |
| Lỗi parse XML | **0** |
| Số page mỗi file | **1** (tất cả) |
| File có nhãn mã UC | **284/284** |
| File có PNG | **284/284** |
| Cell nhỏ nhất / lớn nhất | 9 / 475 |
| Cell trung bình | 90 |
| Kích thước PNG | 3203×2151 → 5329×3587 |

### 2.1. Chất lượng nội dung

Đọc mẫu `seq-UC11-05` (tạo đơn mua vé từ giữ chỗ):

- Tiêu đề: `SEQ-UC11-05 · Tạo đơn mua vé từ giữ chỗ`
- Phụ đề: `1 use case ↔ 1 sequence · Lời gọi/điều kiện giữ tên theo source · Nguồn và phần gộp chi tiết trong TRACEABILITY.md`
- Nhãn message là **nguyên văn biểu thức C#**: `existing.RequestFingerprint.Length > 0 && !string.Equals(...)`, `catch (DbUpdateException ex) when ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_orders_HoldId" }`
- Có đủ fragment `alt` / `opt` / `loop` và ghi chú `[Không đạt authentication / policy đã khai báo]`

**Nhận xét:** mức độ chi tiết **rất cao**, bám source tới từng dòng. Phù hợp làm phụ lục hoặc minh chứng, nhưng **quá chi tiết để in làm hình minh họa** trong báo cáo.

### 2.2. Hạn chế

| Hạn chế | Ảnh hưởng |
|---|---|
| Không file nào ghi trực tiếp đường dẫn `.cs` (0/284) | Muốn truy nguồn phải tra `TRACEABILITY.md` |
| Nhãn chứa code dài | Thu nhỏ khi in sẽ không đọc được |
| 284 file, mỗi file 1 use case | Không thể in hết; chỉ chọn 2–4 sơ đồ tiêu biểu |

## 3. Class diagram (16 file)

| File | Page | Cell | PNG |
|---|---:|---:|---|
| `class-00-tong-quan-nghiep-vu.drawio` | 1 | 148 | ❌ |
| `class-01-identity.drawio` | 54 | 1.406 | ❌ |
| `class-02-catalog.drawio` | 29 | 731 | ❌ |
| `class-03-mapdefinition.drawio` | 7 | 160 | ❌ |
| `class-04-inventory.drawio` | 11 | 233 | ❌ |
| `class-05-booking.drawio` | 28 | 659 | ❌ |
| `class-06-payment.drawio` | 17 | 387 | ❌ |
| `class-07-ticketing.drawio` | 15 | 380 | ❌ |
| `class-08-admission.drawio` | 18 | 452 | ❌ |
| `class-09-media.drawio` | 20 | 459 | ❌ |
| `class-10-notification.drawio` | 34 | 945 | ❌ |
| `class-11-api.drawio` | 16 | 437 | ❌ |
| `class-12-core.drawio` | 19 | 326 | ❌ |
| `class-13-infrastructure.drawio` | 19 | 353 | ❌ |
| `class-15-frontend.drawio` | **223** | 3.686 | ❌ |
| `class-16-android.drawio` | 1 | 13 | ❌ |

### 3.1. Nhận xét

| Vấn đề | Chi tiết |
|---|---|
| **Không có PNG nào** | 16/16 file chỉ có `.drawio`; `class/README.md:55` ghi rõ *"draw.io CLI vẫn không có trên máy"* |
| **`class-14` không tồn tại** | Đánh số nhảy 13 → 15 |
| `class-15-frontend` 223 page | Không thể in; chỉ dùng tra cứu |
| `class-00` là bản tổng quan tốt | 1 page, 148 cell, liệt kê 16 nhóm module kèm "Chi tiết: file · trang N" |

**`class-00` dùng được làm hình tổng quan kiến trúc lớp** nếu render được PNG. Hiện chưa render được vì thiếu draw.io CLI.

### 3.2. Cách render (khi có draw.io CLI)

```powershell
drawio -x -f png -o class-00.png --zoom 2 -b white class-00-tong-quan-nghiep-vu.drawio
```

Hoặc mở file trong diagrams.net → chọn page → **File → Export as → PNG**, zoom 200%, nền trắng.

## 4. Ma trận `diagram → chương → source`

| Hình | Chương | Nội dung | Nguồn | Trạng thái |
|---|---|---|---|---|
| 2.1 | II | Use case tổng quan | `usecase/uc-full-he-thong-v1.png` | ✅ Có PNG |
| 2.2 | II | Use case nhóm mua vé | `usecase/uc-01-mua-ve-v1.png` | ✅ Có PNG |
| 2.3 | II | Use case nhóm soát vé | `usecase/uc-03-soat-ve-v1.png` | ✅ Có PNG |
| 3.1 | III | Kiến trúc tổng thể | **Chưa có** — phải vẽ mới | 🔴 |
| 3.2 | III | ERD tổng quát | **Chưa có** — tổng hợp từ `docs/api-audit/modules/**.md` | 🔴 |
| 3.3 | III | Luồng đặt vé (sequence) | `sequence/by-usecase/seq-UC11-05.png` | ✅ Có PNG |
| 3.4 | III | Luồng check-in (sequence) | `sequence/by-usecase/seq-UC15-01.png` | ✅ Có PNG |
| 3.5 | III | Sơ đồ class tổng quan | `class/class-00-...drawio` | 🟡 Chưa có PNG |
| 3.6 | III | Triển khai (deployment) | **Chưa có** — vẽ từ `docker-compose.yml` | 🔴 |
| 3.7 | III | Giao diện chọn ghế | Ảnh chụp | 🔴 |
| 3.8 | III | Giao diện thanh toán | Ảnh chụp | 🔴 |

## 5. Vấn đề phát hiện

| # | Vấn đề | Mức độ | Xử lý |
|---:|---|---|---|
| 1 | **Không có sơ đồ kiến trúc tổng thể** trong `docs/diagrams/` | Nghiêm trọng | Vẽ mới ở tuần 6 |
| 2 | **Không có ERD tổng thể** — chỉ có ERD từng module trong `api-audit` | Nghiêm trọng | Tổng hợp ở tuần 6 |
| 3 | **Không có sơ đồ triển khai** | Trung bình | Vẽ ở tuần 7 |
| 4 | **16 class diagram chưa có PNG** | Trung bình | Render `class-00` khi có draw.io CLI |
| 5 | `class-15-frontend` 223 page | Thấp | Không dùng cho báo cáo |
| 6 | Sequence quá chi tiết (chứa code) | Thấp | Chỉ chọn 2 sơ đồ tiêu biểu, không in 284 file |
| 7 | 3 dòng source lệch trong TRACEABILITY | Đã sửa | ✅ Đã sửa ở tuần 3 |

## 6. Sơ đồ được chọn

| Ưu tiên | Hình | Nguồn | Lý do |
|---:|---|---|---|
| 1 | Hình 2.1 | `uc-full-he-thong-v1.png` | Bản chính thức, 15 actor + 28 nhóm |
| 2 | Hình 2.2 | `uc-01-mua-ve-v1.png` | Dễ đọc, thể hiện đúng luồng mua vé |
| 3 | Hình 3.3 | `seq-UC11-05.png` | Minh họa cách hệ thống xử lý đơn hàng, có idempotency |
| 4 | Hình 3.4 | `seq-UC15-01.png` | Minh họa check-in, chống dùng lại vé |

## 7. Việc phải làm

- [ ] Tuần 6: vẽ sơ đồ kiến trúc tổng thể + ERD tổng hợp + sơ đồ triển khai.
- [ ] Tuần 6: render `class-00` thành PNG (cần draw.io CLI).
- [ ] Tuần 7: chụp 4–6 ảnh giao diện cho Phụ lục C.
- [ ] Tuần 8: kiểm tra độ phân giải PNG khi in (tối thiểu 150 DPI ở khổ A4).