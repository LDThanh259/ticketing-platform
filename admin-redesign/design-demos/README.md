# Ba hướng thiết kế — Admin Ticketbox

Mở bằng trình duyệt, bấm trực tiếp. Mỗi file là **một HTML độc lập**, có đủ 4 màn hình,
Tweak Panel và phím tắt. Ảnh dùng đường dẫn tương đối `../assets/img/` — giữ nguyên cấu
trúc thư mục khi mở.

| Hướng | File | Logic | Ảnh |
|---|---|---|---|
| **A** | `design-demos/direction-a-pha-luoi.html` | Roulette rơi Memphis → lấy cấu trúc phá lưới, ép palette về brand | `screenshots/a-{overview,table,detail,settings}.png` |
| **B** | `design-demos/direction-b-hang-doc.html` | Chuẩn tham chiếu thật: Vercel Dashboard (Geist) | `screenshots/b-{overview,table,detail,settings}.png` |
| **C** | `design-demos/direction-c-luoi-vignelli.html` | Ủy thác cho Massimo Vignelli — Visible Grid, kinh tế, một họ chữ | `screenshots/c-{overview,table,detail,settings}.png` |

## Bản điểm đo bằng code (không phải cảm nhận)

Model đang chạy không nhận input ảnh nên không tự soi được screenshot.
Mọi nhận xét dưới đây từ `verify.mjs` — đọc computed style thật trong Chromium.

| Tiêu chí | A | B | C |
|---|---|---|---|
| Lỗi console | 0 | 0 | 0 |
| Emoji | 0 | 0 | 0 |
| Ảnh hỏng | 0 | 0 | 0 |
| Request ngoài mạng | 0 | 0 | 0 |
| Màu tím/indigo lọt (hue 250-330) | **2** | **8** | **0** ✅ |
| Chữ dưới WCAG AA | 8 chỗ | 2 chỗ / 34 lượt | 1 chỗ / 33 lượt |
| Cỡ chữ nhỏ nhất (sàn 12px) | **8.25px** | **9px** | **10px** |
| Thẻ tiêu đề `h1` mỗi màn | **không có** | đúng | đúng |
| Tràn ngang ở 390px | 0 | **254px** | 0 |
| Tràn ngang ở 1024px | 0 | 0 | 0 |
| Blur / glassmorphism | 0 | 0 | 0 |

## Phím tắt chung

`Ctrl/⌘ K` palette tìm kiếm · `G` rồi `1-4` đổi màn hình · `/` focus ô tìm kiếm ·
`?` bảng phím tắt · `Esc` đóng lớp phủ · `Ctrl/⌘ B` thu gọn sidebar

## Vì sao cả 3 đều có lỗi

Cả ba agent đều vi phạm sàn cỡ chữ và sàn tương phản, dù spec đã ghi rõ ở §5.
Hai agent còn tự chọn màu nhấn thứ hai rơi vào đúng vùng hue tím mà spec cấm.
Đây là lý do `fix-list.md` tồn tại: **bản cuối không được tin bản nháp, phải đo lại từ đầu.**

## Nguồn ảnh

6 banner từ Wikimedia Commons, CC BY / CC BY-SA — xem `../assets/img/LICENSES.md`.
Không dùng cho sản phẩm thật.
