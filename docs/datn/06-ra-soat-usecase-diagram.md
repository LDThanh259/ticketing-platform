# Tuần 3 — Rà soát use case diagram

Kiểm tra toàn bộ sơ đồ use case trước khi đưa vào báo cáo.

## 1. Phương pháp

| Bước | Cách làm | Kết quả |
|---|---|---|
| 1. Parse | Đọc XML từng file `.drawio`, đếm page và cell | 6/6 file hợp lệ |
| 2. Đối chiếu chéo | So khớp mã UC giữa **sơ đồ** ↔ **TRACEABILITY** ↔ **file sequence** | 284 ↔ 284 ↔ 284 |
| 3. Kiểm chứng nguồn | Mở từng `source_file:line` trong TRACEABILITY, xác nhận có đúng tên method | 281/284 |
| 4. Kiểm chứng route | Kiểm tra 231 dòng `ENDPOINT-COVERAGE.csv` có file tồn tại và số dòng hợp lệ | 231/231 |
| 5. Đọc bao phủ | Đọc `COVERAGE.md`, `README.md` để nắm giới hạn | Xem mục 3 |

## 2. Kết quả kiểm tra

### 2.1. Cấu trúc file

| File | Page | Cell | Mã UC |
|---|---:|---:|---:|
| `uc-00-tong-quan.drawio` | 1 | 35 | 10 |
| `uc-01-mua-ve.drawio` | 1 | 32 | 10 |
| `uc-02-quan-ly-su-kien.drawio` | 1 | 25 | 10 |
| `uc-03-soat-ve.drawio` | 1 | 24 | 9 |
| `uc-04-quan-tri-tai-chinh.drawio` | 1 | 26 | 9 |
| `uc-full-he-thong.drawio` | **42** | 983 | **284** |

### 2.2. Đối chiếu ba nguồn

| Kiểm tra | Kết quả |
|---|---|
| Mã UC trong sơ đồ | 284 |
| Dòng trong `TRACEABILITY.md` | 284 |
| File `seq-UCxx-yy.drawio` | 284 |
| Thiếu ở nguồn nào | **0** |
| Dòng traceability không có link sequence | **0** |
| Dòng traceability không có link source | **0** |

**Kết luận:** bộ use case là **1-1-1 hoàn chỉnh**. Không có use case mồ côi.

### 2.3. Kiểm chứng đường dẫn source

Đã mở từng `source_file` và kiểm tra dòng được trích có nằm gần đúng khai báo method.

| Chỉ số | Giá trị |
|---|---:|
| Tổng số dòng kiểm tra | 284 |
| Khớp (kể cả neo vào dòng `[Http*]` attribute) | **281** |
| Lệch | **3** (1,1%) |

**3 dòng lệch — cùng trong `VenuesController.cs`:**

| Mã UC | TRACEABILITY ghi | Thực tế | Lệch |
|---|---|---|---|
| UC09-01 | `VenuesController.cs:37` | `CreateVenue` ở dòng **52–53** | ~15 dòng |
| UC09-02 | `VenuesController.cs:60` | `UpdateVenue` ở dòng **75–76** | ~15 dòng |
| UC09-03 | `VenuesController.cs:83` | `GetVenue` ở dòng **98–99** | ~15 dòng |

Nguyên nhân: file bị chèn thêm sau khi TRACEABILITY được sinh. **Phải sửa 3 dòng này** trước khi trích dẫn trong báo cáo.

### 2.4. Kiểm chứng bảng endpoint

| Chỉ số | Giá trị |
|---|---:|
| Số dòng | **231** |
| `api-host` | 229 |
| `worker-host` | 2 (`/health/live`, `/health/ready`) |
| File source không tồn tại | **0** |
| Số dòng ngoài phạm vi file | **0** |
| Bộ 3 trùng `(host, verbs, route)` | **0** |

**Phân bố HTTP method:**

| Method | Số lượng |
|---|---:|
| GET | 101 |
| POST | 98 |
| PUT | 13 |
| DELETE | 12 |
| PATCH | 3 |
| GET + POST (1 route) | 1 |
| HUB (SignalR) | 2 |
| HEALTHCHECKS | 1 |
| **Tổng** | **231** |

## 3. Vấn đề phát hiện

| # | Vấn đề | Mức độ | Xử lý |
|---:|---|---|---|
| 1 | **3 dòng source lệch** trong TRACEABILITY (`VenuesController.cs`) | Thấp | Sửa lại số dòng |
| 2 | **VNPAY là actor** trong cả 6 sơ đồ, nhưng `Payment:Vnpay:Enabled=false` | Trung bình | Giữ sơ đồ, thêm chú thích "VNPAY chỉ map khi bật cấu hình" |
| 3 | **5 sơ đồ `uc-00`…`uc-04` đã bị thay thế** — chỉ 48 use case, không phản ánh đủ 284 | Trung bình | Không dùng làm căn cứ độ đầy đủ; chỉ dùng minh họa |
| 4 | **`uc-full-he-thong` có 42 page** nhưng chỉ 1 PNG (trang tổng quan) | Trung bình | Dùng PNG tổng quan; phần chi tiết tra trong `.drawio` |
| 5 | **Không có draw.io CLI** trên máy | Trung bình | Không render/kiểm tra mắt được; phải dùng PNG có sẵn |
| 6 | **Không có ERD, không có sơ đồ kiến trúc** trong `docs/diagrams/` | Nghiêm trọng | Phải tạo mới (tuần 4/6) |
| 7 | `docs/security/authentication-authorization.md` còn ghi Keycloak | Nghiêm trọng | Không dùng làm nguồn chính (đã ghi ở tuần 2) |
| 8 | Trang `AccountDevicesPage` là placeholder "sắp có" | Thấp | Không đưa vào báo cáo như chức năng đã có |

## 4. Sơ đồ được chọn cho báo cáo

| Hình | Nội dung | File | Lý do |
|---|---|---|---|
| **Hình 2.1** | Sơ đồ use case tổng quan | `uc-full-he-thong-v1.png` (3546×2291) | Trang "00 · Tổng quan toàn hệ thống": 15 actor + 28 nhóm chức năng, là bản chính thức thay thế 5 sơ đồ cũ |
| **Hình 2.2** (tùy chọn) | Use case nhóm mua vé | `uc-01-mua-ve-v1.png` (1522×1028) | Chi tiết 10 use case, dễ đọc khi in A4 |
| **Hình 2.3** (tùy chọn) | Use case nhóm soát vé | `uc-03-soat-ve-v1.png` | Bổ trợ chương III |
| Phụ lục | Danh mục 284 use case | `TRACEABILITY.md` | Không in toàn bộ; trích 1 bảng 28 nhóm |

**Không dùng:** 5 sơ đồ `uc-00`…`uc-04` làm hình chính (đã bị thay thế), chỉ dùng khi cần bản đơn giản.

**Chú thích bắt buộc khi dùng Hình 2.1:**

> Hình 2.1. Sơ đồ use case tổng quan. Nguồn: `docs/diagrams/usecase/uc-full-he-thong.drawio`. Actor VNPAY chỉ hoạt động khi `Payment:Vnpay:Enabled=true`; ở cấu hình MVP hiện tại, provider đang dùng là PayPal.

## 5. Việc phải làm

- [ ] Sửa 3 số dòng trong `TRACEABILITY.md` (`VenuesController.cs`: 52, 75, 98).
- [ ] Thêm chú thích VNPAY vào Hình 2.1.
- [ ] Tuần 4: kiểm tra 284 sequence + 16 class diagram, render PNG cho sơ đồ được chọn.