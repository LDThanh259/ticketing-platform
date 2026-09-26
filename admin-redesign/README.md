# Ticketbox — Redesign Màn hình Quản trị

Prototype single-file cho Admin Dashboard của **Ticketbox** (nền tảng bán vé sự kiện VN).
Chạy bằng cách **mở thẳng file bên dưới bằng trình duyệt** — không cần server, không cần build.

## Bàn giao chính

**`Ticketbox Admin Redesign.html`** — 282 KB, một file duy nhất, ảnh đã nhúng base64.
Copy đi đâu cũng chạy (đã kiểm chứng bằng cách copy ra thư mục cô lập rồi mở).

Hướng thiết kế được chọn: **C — Lưới Vignelli** (xem `direction-approved.md`).

### 4 màn hình
1. **Tổng quan vận hành** — 6 KPI, biểu đồ GMV 14 ngày, share doanh thu theo danh mục, feed hoạt động, bảng cần chú ý
2. **Quản lý sự kiện** — tìm, lọc trạng thái/ngày, sắp xếp, phân trang, chọn nhiều + bulk action, menu từng dòng
3. **Chi tiết sự kiện** — form 2 cột, validation thật, lịch diễn, loại vé, toggle, dropzone ảnh bìa
4. **Cài đặt & phân quyền** — ma trận 5 vai trò × 12 quyền + 4 nhóm cấu hình hệ thống

### Phím tắt
`Ctrl/⌘K` palette · `G` rồi `1-4` đổi màn hình · `/` tìm · `?` bảng phím tắt · `Esc` đóng · `Ctrl/⌘B` thu gọn sidebar · `T` ẩn/hiện Tweak Panel

### Tweak Panel
Góc phải: màu nhấn · cỡ chữ · bo góc · mật độ. Lưu `localStorage`, giữ qua reload.
Nhấn **T** để ẩn hẳn khi cần chụp ảnh hoặc review — panel không bao giờ che nội dung.

## Lượt sửa v2 (sau khi bàn giao bản đầu)

Sửa trực tiếp trên bản bàn giao. Nguồn sự thật vẫn là `design-demos/direction-c-luoi-vignelli.html`,
`build-final.mjs` dựng lại file cuối — tránh hai file lệch nhau.

| # | Vấn đề | Nguyên nhân | Cách sửa |
|---|---|---|---|
| 1 | Chip "Ctrl K" trôi ra dưới header | `.searchbtn` khai báo `grid-template-columns:1fr auto` nhưng có **3** phần tử con → phần tử thứ 3 rơi xuống hàng 2, tràn khỏi nút cao 32px | Đổi thành `auto minmax(0,1fr) auto`, thêm cắt chữ bằng ellipsis |
| 2 | Nhãn trục Y chồng lên nhau, cột thấp | `ph = B - T` lấy **chênh lệch mép dưới trừ mép trên** thay vì chiều cao vùng vẽ → vùng vẽ chỉ cao 20px, 5 mốc dồn vào 20px | `PB = H-B` (mép dưới), `ph = PB-T` |
| 3 | "GMV hôm nay" nằm đè trục X | Dòng đó và nhãn ngày cùng nằm ở `y = B+16`; lại vì `ph` sai nên `B` hoá thành mép dưới vùng vẽ | Chuyển "GMV hôm nay" ra legend đầu panel |
| 4 | Biểu đồ co nhỏ, chữ 7px | `viewBox` 700px bị ép về ~430px nên mọi ký tự bị scale theo | Dựng SVG ở đúng pixel thật của khung chứa, vẽ lại khi đổi kích thước |
| 5 | Tooltip chặn chuột, không dịch được giữa các cột | `<g id="gmvTip">` mặc định nhận sự kiện chuột | `pointer-events:none` trên `.gtip` |
| 6 | "0 Offline" / "1 Online" | Mã enum API lọt thẳng ra nhãn nút | Bỏ mã ở nhãn, `data-v` giữ nguyên giá trị số |
| 7 | "0 Nháp" trong mảnh vé | Hằng `ST_DESC` ghép số thứ tự | Xoá hằng, hiện "Hình thức: Offline" |
| 8 | 164px trống dưới bảng ở 1440×900 | Nội dung màn 2 ngắn hơn khung, không có gì đổi chiều cao | Vùng bảng `flex:1`, phân trang neo đáy panel; **hàng giữ nguyên `--row`** |
| 9 | Quá nhiều chữ in hoa | 9 chỗ `text-transform:uppercase` | Bỏ ở `.lab`/`.tbl th`/`.mx th`/`.pal-g`/`.stub-s`/`.show-h`/Tweak; **giữ** ở `.kpi-l` và `.bd` (badge trạng thái), giảm `.kpi-l` từ `.1em` → `.06em` |
| 10 | Đường đứt nét xuất hiện ở 8 chỗ | Dùng như hoạ tiết | Giữ 3 chỗ **mang nghĩa** (ảnh bị khoá · nháp · vùng tải ảnh), 5 chỗ còn lại đổi sang đường liền |
| 11 | Logo là hình tôi tự vẽ | Không có tài sản nào trong repo (kết luận sai) | Dùng `src/assets/img/layout/logoWhite.png` thật, xoá glyph tự vẽ |

### Kết quả đo lại sau khi sửa

| Hạng mục | Kết quả |
|---|---|
| Chip "Ctrl K" trong nút | ✅ 1440 & 1024 · 390 ẩn theo thiết kế |
| Trục Y chồng lấn | ✅ 0 (5 mốc @1440/1024, 3 mốc @390) |
| Trục X chồng lấn | ✅ 0 (14 nhãn @1440/1024, 7 @390) |
| Tooltip | ✅ 42/42 tổ hợp bar × bề rộng: trong khung, không đè nhãn, không chặn chuột |
| Mã enum lọt ra UI | ✅ 0 (nút vẫn giữ `data-v=0/1`) |
| Tràn ngang ngoài ý muốn | ✅ 0 — chỉ bảng cuộn ngang có chủ ý (1080px trong khung hẹp) |
| Khoảng trống cuối màn 2 | 164px → **6px** đệm, không cuộn trang |
| Logo | ✅ nạp thật 41×41 → hiển thị 24×24, còn hiện khi thu gọn rail |
| Tương phản / cỡ chữ / tím lọt | ✅ 0 / ≥12px / 0 — cả 4 màn ở 1440, 1024, 390 |
| Phép thử tương tác | ✅ 14/14 · 0 lỗi console |
| Mở từ thư mục cô lập | ✅ chỉ cần 1 file |

Ảnh chụp: `screenshots/v2-1..4-*.png` (desktop 1440×900) và `screenshots/v2-m1..m3-*.png` (390×844).


| File | Vai trò |
|---|---|
| `design-spec.md` | Spec chung cho 3 hướng — sản phẩm, dữ liệu thật, ràng buộc, motif |
| `brand-spec.md` | Lý lẽ asset: bảng màu trích từ source, tài liệu ảnh, danh sách cấm |
| `direction-approved.md` | **Nguyên văn** lựa chọn của user + thứ tự ưu tiên sửa |
| `fix-list.md` | 6 nhóm lỗi phát hiện ở bản nháp và trạng thái sau khi sửa |
| `design-demos/` | 3 hướng nháp + ảnh chụp |
| `screenshots/` | Ảnh bàn giao |

## Script kiểm chứng (chạy lại được)

| Script | Việc |
|---|---|
| `verify.mjs` | 1 màn: emoji, ảnh hỏng, request ngoài, tương phản, tím lọt, tràn ngang |
| `verify-all.mjs` | **Cả 4 màn** — tương phản và cỡ chữ khác nhau giữa các màn, phải đo từng màn |
| `smoke.mjs` | 14 phép thử tương tác bằng click thật (lọc, chọn dòng, validate, công tắc, tweak) |
| `contrast-math.mjs` | Tính oklch → sRGB → tỷ lệ tương phản, dò ra ngưỡng lightness đạt AA |
| `check-headings.mjs` | Kiểm tra thẻ tiêu đề có nhìn thấy được không |
| `shoot.mjs` | Chụp màn hình + báo lỗi console |
| `build-final.mjs` | Nhúng ảnh base64, xuất 1 file |

## Kết quả kiểm chứng bản cuối

| Hạng mục | Kết quả |
|---|---|
| Lỗi console (14 phép thử tương tác) | **0** |
| Emoji · ảnh hỏng · request ngoài mạng | **0** |
| Màu tím/indigo lọt (hue 250-330) | **0** |
| Chữ dưới WCAG AA | **0** (cả 4 màn, ở 1440 / 1024 / 390) |
| Cỡ chữ nhỏ nhất | **12px** — kể cả khi kéo Tweak Panel về min |
| Tràn ngang | **0** ở 1440 / 1024 / 390 |
| Thẻ `h1` | đúng 1 mỗi màn |
| Phép thử tương tác | **14/14** |

## Sửa trong quá trình làm (đều là lỗi thật, không phải cảm nhận)

1. **Thang chữ thiếu tương phản** — `--c-dim` dùng đúng token `--tbx-dim: #6b7280` của repo nhưng token đó chỉ 3.18:1. Tính lại thành thang `14 : 7.4 : 4.55`, cả 3 bậc đều đạt AA.
2. **Cỡ chữ 10-11px** ở avatar / badge / ghi chú logo → đưa về thang, đặt sàn cứng `max(12px, …)` trong chính thang chữ.
3. **Badge "7" vô hình** trên nav item đang active (chữ `ink` trên nền `ink`, tương phản 1.00:1) — đúng lúc đang duyệt sự kiện.
4. **Lỗi form không tự gỡ** — sửa xong ô vẫn đỏ viền, phải bấm Lưu lần nữa mới biết.
5. **Phím tắt chết sau khi dùng Tweak Panel** — lớp chặn "đang gõ" nuốt luôn `input[type=range]`.
6. **Swatch màu trỏ tới giá trị cũ** đã bị thay tương phản.
7. **Chiều cao vùng vẽ biểu đồ sai đơn vị** (`ph = B-T`) — 5 mốc trục Y dồn vào 20px. Chi tiết ở bảng lượt sửa v2.
8. **Tooltip chặn chuột** — không dịch được giữa hai điểm dữ liệu.

## Việc chưa làm / cần người quyết

- **Logo: tôi đã báo sai trước đây.** Tôi từng nói repo không có file logo nào. Thực tế có `production/frontend/src/assets/img/layout/logoWhite.png` (41×41, glyph trắng đơn sắc trên nền trong suốt) — và đã dùng nó thay cho mark tự vẽ. Nhưng: `Header.tsx` **không dùng** file này, nên nó là tài sản bị bỏ quên chứ không phải bản thương hiệu đang chạy; 41×41 cũng là kích thước icon app, không phải bộ logo đầy đủ. Chữ "Ticketbox" bên cạnh là chữ tôi đặt, khớp `index.html` và `Footer.tsx`. **Cần bạn xác nhận bằng mắt xem hình đó có đúng là logo Ticketbox không** — tôi đo được đặc tính ảnh nhưng không xem được nội dung. Nhãn dưới logo ghi rõ "logoWhite.png từ repo · chờ duyệt".
- **Ảnh sự kiện là ảnh minh hoạ**, lấy từ Wikimedia Commons (CC BY / CC BY-SA) — xem `assets/img/LICENSES.md`. Không dùng cho sản phẩm thật. Ảnh `b5.jpg` là boxing trẻ em, dùng cho sự kiện giả định.
- **Dữ liệu là mô phỏng** theo đúng DTO/enum thật của repo, không phải số liệu vận hành.
- **Chưa đấu với API thật** — đây là prototype giao diện, dữ liệu nằm trong file.
- **`Header.tsx:50` ghi "TicketHub"** trong khi toàn repo là "Ticketbox" — nợ kỹ thuật riêng, chưa sửa.
- Cần người có gu thiết kế xác nhận bằng mắt: ảnh CC có phù hợp làm banner minh hoạ không, mật độ bảng có chịu được khi ngồi 8 tiếng không, và việc bỏ in hoa ở hầu hết nhãn có còn giữ được nhịp thị giác không (tôi giữ in hoa ở nhãn KPI và badge trạng thái).
- **Tôi không xem được ảnh chụp.** Mọi kết luận trên đến từ đo bằng script, không từ nhìn. 7 ảnh `screenshots/v2-*.png` cần bạn mở xem.
