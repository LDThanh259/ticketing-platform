# Hoàn thiện báo cáo ĐATN — sổ làm việc

Kế hoạch 8 tuần hoàn thiện `docs/DATN-BaoCaoMau.docx` thành báo cáo có nội dung và minh chứng khớp mã nguồn hiện tại.

- Bản mẫu hiện tại: [DATN-BaoCaoMau.docx](../DATN-BaoCaoMau.docx), [DATN-BaoCaoMau.pdf](../DATN-BaoCaoMau.pdf)
- Script sinh DOCX: [scripts/generate_datn_sample.py](../../scripts/generate_datn_sample.py)
- Ngày bắt đầu: chưa chốt. Tuần 1–8 là thứ tự tương đối, chưa gắn ngày lịch.

## Tài liệu trong sổ làm việc

| File | Nội dung | Tuần |
|---|---|---|
| [01-kiem-ke-bao-cao-mau.md](01-kiem-ke-bao-cao-mau.md) | Kiểm kê cấu trúc DOCX, bảng, placeholder, lỗi bố cục | 1 |
| [02-ma-tran-muc-bao-cao-nguon.md](02-ma-tran-muc-bao-cao-nguon.md) | Ma trận `mục báo cáo → nguồn` trong repo | 1 |
| [03-danh-muc-diagram.md](03-danh-muc-diagram.md) | Kiểm kê toàn bộ diagram và đề xuất sơ đồ đưa vào báo cáo | 1 |
| [04-thong-tin-con-thieu.md](04-thong-tin-con-thieu.md) | Thông tin cần sinh viên/trường bổ sung | 1 |
| [05-su-that-du-an.md](05-su-that-du-an.md) | Bảng sự thật dự án kèm bằng chứng, danh sách điều không được viết | 2 |
| [06-ra-soat-usecase-diagram.md](06-ra-soat-usecase-diagram.md) | Rà 6 sơ đồ use case, đối chiếu 284 UC ↔ source ↔ sequence | 3 |
| [07-ra-soat-sequence-class-diagram.md](07-ra-soat-sequence-class-diagram.md) | Rà 284 sequence + 16 class, ma trận diagram → chương → source | 4 |
| [08-finalize-checklist.md](08-finalize-checklist.md) | Checklist nghiệm thu, vướng mắc PDF, việc còn lại | 8 |
| [09-diagrams-and-screenshots.md](09-diagrams-and-screenshots.md) | 4 loại sơ đồ, ảnh chụp từ Docker Compose, link demo | GĐ 2 |
| [10-core-usecase-catalog.md](10-core-usecase-catalog.md) | Danh mục 29 use case cốt lõi (đóng băng), tiêu chí, lý do loại | GĐ 3 |
| [usecases/](usecases/) | Đặc tả backend **29 UC** thuộc 9 nhóm 07–15 (đủ theo catalog) — 5 mục theo skill `backend-usecase-report` | GĐ 4–8 |
| [11-demo-data-plan.md](11-demo-data-plan.md) | Entity, số lượng, IDs, trạng thái và bất biến của dataset demo local | Dữ liệu demo |
| [12-demo-flow.md](12-demo-flow.md) | Chạy seed, booking, PayPal sandbox, QR, check-in và reset an toàn | Dữ liệu demo |
| [13-demo-capture.md](13-demo-capture.md) | Checklist route, vai trò và record cần cho từng ảnh báo cáo | Dữ liệu demo |

## Nguyên tắc làm việc

1. **Nguồn tin cậy:** `docs/00-tong-quan/` (SSOT) → `production/` (source) → `docs/reports/` (bằng chứng). Không dùng bản mẫu làm căn cứ sự thật.
2. **Không suy diễn:** tính năng chỉ được mô tả là "đã triển khai" khi có code hoặc bằng chứng runtime. Ghi rõ "chưa xác minh" khi thiếu.
3. **Tách commit:** mỗi tuần hoặc mỗi chương một commit, message một dòng.
4. **Không bịa số liệu:** số liệu kiểm thử, hiệu năng, tỷ lệ pass chỉ lấy từ báo cáo có thật hoặc từ lần chạy thật.

## Quyết định đã chốt

| Vấn đề | Quyết định | Ngày |
|---|---|---|
| Nguồn sửa báo cáo | Sửa `scripts/generate_datn_sample.py` rồi sinh lại DOCX | Tuần 1 |
| Quy định của khoa | Chưa có; theo mẫu hiện tại và đánh dấu chỗ cần xác nhận | Tuần 1 |
| Hạn nộp | Chưa chốt; làm tuần tự | Tuần 1 |
| Minh chứng | Được chạy test và chụp màn hình hệ thống | Tuần 1 |

## Trạng thái

| Tuần | Nội dung | Trạng thái |
|---|---|---|
| 1 | Kiểm kê | ✅ Hoàn tất |
| 2 | Xác minh sự thật dự án | ✅ Hoàn tất |
| 3 | Rà use case diagram | ✅ Hoàn tất |
| 4 | Rà sequence/class diagram | ✅ Hoàn tất |
| 5 | Chương I + Chương II | ✅ Hoàn tất |
| 6 | Chương III (kiến trúc, CSDL, API, giao diện) | ✅ Hoàn tất |
| 7 | Chương III (triển khai, bảo mật, kiểm thử) + kết luận | ✅ Hoàn tất |
| 8 | Hoàn thiện, xuất PDF, nghiệm thu | ✅ DOCX + PDF (trước khi tích hợp UC: 33 trang) |
| GĐ 2 | 4 loại sơ đồ + ảnh giao diện + link demo | 🟡 Thiếu link public, thiếu ảnh thanh toán/check-in |
| GĐ 3 | Danh mục UC cốt lõi | ✅ 29 UC, có sequence 1:1 |
| GĐ 4 | Đặc tả backend nhóm 08/09/10 | ✅ 3 file, 9 UC |
| GĐ 5 | Đặc tả backend nhóm 07 | ✅ 1 file, 6 UC |
| GĐ 6 | Đặc tả backend nhóm 11 | ✅ 1 file, 5 UC |
| GĐ 7 | Đặc tả backend nhóm 12 | ✅ 1 file, 4 UC |
| GĐ 8 | Đặc tả backend nhóm 13/14/15 | ✅ 1 file, 5 UC (tổng 29/29) |
| GĐ 9 | Tích hợp catalog + đặc tả vào DOCX/PDF | ✅ Chương IV: 29 UC, 38 hình (9 use case + 29 sequence), 237 trang |
| Dữ liệu demo | Seed, media MinIO, catalog/map/inventory, booking, ticket/QR, check-in và capture | 🟡 Luồng nội bộ đã chạy; settlement dùng webhook mô phỏng. PayPal buyer approval/capture thật còn thiếu; QR trong ảnh cần che trước khi công bố |
