# Design Spec — Admin Dashboard redesign cho Ticketbox

> **Đây là input DUY NHẤT chung cho cả 3 hướng thiết kế.** Ba hướng đọc cùng file này,
> không đọc bản của nhau. Khác biệt nằm ở **diễn giải thiết kế**, không nằm ở nội dung.
>
> Version: 1.0 · Ngày: 2026-08 · Trạng thái: chờ user chọn hướng

---

## 1. Sản phẩm này là gì

**Ticketbox** — nền tảng bán vé sự kiện tại Việt Nam (React SPA, Vite + Tailwind, tiền tệ
VND, cổng thanh toán VNPAY). Đây là **Admin Dashboard**: bảng điều khiển vận hành cho
nhân viên nền tảng, không phải trang bán hàng cho khách.

Đối tượng thật (từ `docs/product/mvp-scope.md`):
- **Platform Admin** — duyệt organizer/sự kiện, hỗ trợ giao dịch, can thiệp có phân quyền.
- **Event Manager (CSKH)** — quản lý nội dung, suất diễn, giá, inventory.

**Công việc hằng ngày của họ:** mở trang vào buổi sáng, thấy có bao nhiêu sự kiện đang chờ
duyệt, xử lý hết hàng chục cái trong ~30 phút, rồi nhảy sang một đơn vé khách đang khiếu nại.
Họ ở trước màn hình 24", dùng chuột **và** bàn phím, ngồi đó cả ngày.

**Điều này quyết định mọi thứ**: đây là giao diện **công cụ**, không phải giao diện trình diễn.
Nó được phép thú vị — nhưng chỉ sau khi nó nhanh, đọc được, và không đánh đốt mắt người
ngồi nhìn nó 8 tiếng.

## 2. Bối cảnh: cái đang bị thay thế

Admin hiện tại (`production/frontend/src/views/admin/default/index.tsx`) là **nguyên mẫu
Horizon UI chưa bao giờ được Việt hoá**: sáu stat card `Earnings $350.4 / Spend this month /
Sales / Your balance / New Tasks / Total Projects`, icon **emoji** 📊💰📈🏦✅🗂️, chín component
mẫu (TotalSpent, WeeklyTraffic, PieCard, MiniCalendar…), dữ liệu không liên quan gì đến vé.
`routes.ts` dùng emoji cho cả 17 route. Logo Home là 🎟️.

**Việc cần làm: thay toàn bộ bằng một hệ thống UI/UX hiện đại, tối giản, hiệu năng cao.**

## 3. Bốn màn hình phải có (state-driven, không reload)

| # | Màn hình | Nội dung bắt buộc |
|---|---|---|
| 1 | **Tổng quan** | 4–6 KPI thật · biểu đồ doanh thu & lưu lượng (SVG/CSS thuần, **không thư viện**) · feed hoạt động gần đây + bảng sự kiện cần chú ý |
| 2 | **Quản lý dữ liệu** | Bảng sự kiện: search, lọc theo trạng thái + ngày, sắp xếp, phân trang, **chọn nhiều + bulk actions**, menu hành động từng dòng, trạng thái rỗng/đang tải |
| 3 | **Chi tiết & chỉnh sửa** | Form 2 cột: thông tin chính, lịch diễn, loại vé, **toggle switches**, **dropzone upload ảnh bìa**, **validation UI** (lỗi inline, trạng thái focus), thanh hành động dính đáy |
| 4 | **Cài đặt & phân quyền** | Ma trận **Vai trò × Quyền**, cấu hình hệ thống (bảo mật, duyệt nội dung, thanh toán, thông báo) bằng toggle + input |

Bố cục chính: **Sidebar thu gọn/mở rộng** · **Topbar** (search, quick actions, notifications,
profile) · **Main content area**.

## 4. Hệ màu — KHÓA, cả 3 hướng dùng chung

Brand Ticketbox đã có token chính thức `--tbx-*` trong `src/shared/tokens.css`.
**Cả 3 hướng phải nằm trong hệ này.** Được phép **tính lại bậc độ bằng `oklch()` từ cùng một
hue** (hover / active / soft / focus ring / contrast-safe) — đó **không phải** phát minh màu mới.

| Vai trò | Giá trị gốc | Ghi chú |
|---|---|---|
| Nền chính | `#0d0f10` | gần đen, hơi lạnh |
| Surface | `#1a1c1e` | card/panel |
| Surface elevated | `#222528` | hover, popover, menu |
| **Accent (duy nhất)** | `#00e676` | xanh lá thương hiệu — dùng **đúng một ý nghĩa** mỗi màn hình |
| Accent 600 | `#1fd15a` | hover |
| Accent 700 | `#00c853` | pressed / active |
| Accent soft | `rgba(0,230,118,0.16)` | nền badge/icon, không phải gradient |
| Info | `#00b0ff` | trạng thái trung tính / thông tin |
| Ink | `#f3f4f6` | chữ chính |
| Muted | `#9ca3af` | chữ phụ |
| Dim | `#6b7280` | **chỉ hint**, không dùng cho dữ liệu |
| Border | `rgba(255,255,255,0.08)` | |

Trạng thái ngữ nghĩa (dùng cho badge trạng thái — phải đọc được khi in đen trắng):
Chờ duyệt = accent · Đã xuất bản = info · Nháp = muted · Hoàn tất = xanh trầm ·
Hủy = đỏ trầm `#e5484d` (dùng **đậm trầm**, không dùng đỏ neon).

**Cấm tuyệt đối**: tím/indigo, gradient tím, neon glow, glassmorphism blur lấp lánh,
emoji làm icon, màu rực rỡ không thuộc hệ.

## 5. Chữ

Một họ chữ duy nhất cho toàn hệ: `Be Vietnam Pro` → `Inter` → `system-ui` (đúng stack
brand đang dùng trong `tailwind.config.ts`). **Không font thứ hai** trừ số liệu kỹ thuật
(tabular figures) — số tiền, số vé, số phần trăm **phải dùng `font-variant-numeric: tabular-nums`**
để chúng không nhảy cột khi cập nhật.

Cỡ chữ tối thiểu: nội dung ≥14px, nhãn/hint ≥12px. Tương phản nội dung ≥4.5:1.

## 6. Icon

Dùng **inline SVG stroke-style giống Lucide** (`stroke-width: 1.5`, `stroke-linecap: round`,
khung 24×24 viewBox, kích thước 16/18/20px). Không thêm thư viện, không dùng emoji.
Dùng icon **khi nó mang thông tin** (trạng thái hành động, loại nhóm nav) — **không** dùng
icon trang trí bám theo mỗi tiêu đề.

## 7. Logo

Repo **không có file logo vector nào** — logo hiện tại là emoji 🎟️ trong `Header.tsx`.
Vẽ **mark vé tối giản SVG, một màu accent**, đặt cạnh wordmark `Ticketbox`.
Bắt buộc kèm nhãn nhỏ trong file prototype: `logo nháp — cần duyệt`.

## 8. Dữ liệu mô phỏng — DÙNG CHUNG, ĐÚNG NGUYÊN VĂN

> Không bịa dữ liệu trông "như data". Bộ dưới đây bám đúng enum và kiểu DTO thật
> (`CatalogEventDto` trong `src/shared/catalogApi.ts`). Tiền tệ VND. Ngày ISO `2026-MM-DD`.
> Ghi chú nguồn dữ liệu ngay trong file HTML (một dòng chữ nhỏ trong footer hoặc comment).

**Trạng thái sự kiện (enum thật):** `0 Nháp` · `1 Chờ duyệt` · `2 Đã xuất bản` ·
`3 Hoàn tất` · `4 Đã hủy`. **Chế độ:** `0 Offline` · `1 Online`.

| id | Tiêu đề sự kiện | Ban tổ chức | Danh mục | Chế độ | Ngày | Trạng thái | Vé đã bán | Doanh thu (VND) |
|---|---|---|---|---|---|---|---|---|
| EV-1043 | Đại nhạc hội Sơn Tùng M-TP — Huyên Khang 2026 | Công ty CP Giải trí S-T M-TP | Âm nhạc | Offline | 2026-06-14 | 1 Chờ duyệt | — | — |
| EV-1042 | UEFA Champions League Final 2026 | beIN Sports Việt Nam | Thể thao | Offline | 2026-05-30 | 1 Chờ duyệt | — | — |
| EV-1041 | Hội thảo Marketing 2026: Growth trong kỷ nguyên dữ liệu | Nielsen Việt Nam | Hội thảo | Online | 2026-01-18 | 1 Chờ duyệt | — | — |
| EV-1040 | Triển lãm "Sắc màu Đông Dương" | Bảo tàng Mỹ thuật Việt Nam | Triển lãm | Offline | 2026-01-20 | 1 Chờ duyệt | — | — |
| EV-1039 | Talkshow "Khởi nghiệp 40 tuổi" | Hanoi Hub | Hội thảo | Offline | 2026-03-09 | 1 Chờ duyệt | — | — |
| EV-1038 | Concert yêu thương — Mỹ Tâm | Warner Music Việt Nam | Âm nhạc | Offline | 2026-03-22 | 2 Đã xuất bản | 12.480 | ₫2.994.000.000 |
| EV-1037 | Liên hoan nhạc nhẹ Đêm Màu Xanh | Trung tâm Thánh ca Hà Nội | Âm nhạc | Offline | 2026-02-05 | 0 Nháp | — | — |
| EV-1036 | Kịch "Bốn Cô Dâu" | Nhà hát Tuồng Hà Nội | Nghệ thuật | Offline | 2026-03-15 | 2 Đã xuất bản | 3.120 | ₫561.600.000 |
| EV-1035 | Đêm nhạc Jazz phố 25 — Quận 1 | Le Garden 39 Lê Duẩn | Âm nhạc | Offline | 2026-02-28 | 2 Đã xuất bản | 860 | ₫172.000.000 |
| EV-1034 | Giải vô địch Quốc gia bóng chuyền 2026 | Liên đoàn bóng chuyền VN | Thể thao | Offline | 2026-04-12 | 2 Đã xuất bản | 9.340 | ₫654.000.000 |
| EV-1033 | Giải đấu boxing chuyên nghiệp — VN Boxing Cup | Liên đoàn boxing VN | Thể thao | Offline | 2026-04-11 | 3 Hoàn tất | 1.940 | ₫388.000.000 |
| EV-1032 | Lễ hội Ẩm thực vùng Tây Bắc | Du lịch Tây Bắc | Ẩm thực | Offline | 2026-04-25 | 4 Đã hủy | — | — |
| EV-1031 | Webinar: Pháp luật số cho doanh nghiệp 2026 | LuatPartner | Hội thảo | Online | 2026-04-30 | 0 Nháp | — | — |
| EV-1030 | Festival Ẩm thực & Du lịch Nha Trang 2026 | Vinpearl Nha Trang | Ẩm thực | Offline | 2026-06-20 | 0 Nháp | — | — |
| EV-1029 | Đêm nhạc acoustic cải lời | Cafe Louvang | Âm nhạc | Offline | 2026-06-08 | 1 Chờ duyệt | — | — |
| EV-1028 | Đêm nhạc Trịnh Công Sơn — Khúc Nhạc Đêm Đông | Hải Phòng Culture | Âm nhạc | Offline | 2026-05-13 | 1 Chờ duyệt | — | — |

**Ảnh bìa sự kiện** — dùng đúng 6 file này, ánh xạ cứng, không tự tạo thêm:
`b1.jpg` (concert) · `b2.jpg` (sân khấu) · `b3.jpg` (sân vận động) · `b4.jpg` (lễ hội) ·
`b5.jpg` (thể thao đối kháng) · `b6.jpg` (hội thảo/sân khấu nói).
Đường dẫn tương đối: `../assets/img/b1.jpg` … `../assets/img/b6.jpg`
(Sẽ được nhúng base64 thành single-file sau khi chọn hướng.)

**KPI màn hình Tổng quan:**
`Sự kiện chờ duyệt 7 (+3 hôm qua)` · `GMV hôm nay ₫184.250.000` ·
`Vé bán 7 ngày 12.480` · `Tỷ lệ duyệt 24h 92%` · `Tổ chức đang hoạt động 248` ·
`Khiếu nại đang mở 4`. Biểu đồ: cột GMV 14 ngày (kèm đường phí nền tảng 2%),
và cột ngang share doanh thu theo danh mục.

**Feed hoạt động (mô phỏng, đúng giọng hệ thống thật):**
- `Nguyễn Minh Khoa (BTC) sửa sự kiện EV-1043` · 8 phút trước
- `Bạn đã duyệt "Concert yêu thương — Mỹ Tâm"` · 24 phút trước
- `S-T M-TP gửi sự kiện mới, cần duyệt` · 41 phút trước
- `Hệ thống bỏ qua 2 callback thanh toán trùng` · 1 giờ trước
- `Khoá tài khoản check-in tại Cổng 3 — Lê Thị Mai` · 2 giờ trước

**Vai trò & quyền (màn hình 4) — dùng key thật:**
`Platform Admin` · `Kiểm duyệt viên` · `CSKH Event Manager` · `Organizer Owner` · `Check-in Staff`.
Quyền: `catalog.events.read.admin`, `catalog.events.approve.global`, `identity.users.read.global`,
`identity.roles.manage.global`, `identity.permissions.manage.global`, `identity.audit.read.global`,
`identity.organizations.read.global`, `booking.orders.read.global`, `inventory.tickets.manage.org`,
`payment.refunds.approve.global`, `media.assets.read.global`, `security.mfa.enforce`.
Nguyên tắc nghiệp vụ phải thể hiện: **duyệt sự kiện bắt buộc có MFA**, **từ chối bắt buộc
phải nhập lý do**, **mọi thao tác phân quyền đều vào audit log**.

## 9. form — năm câu hỏi đã trả lời

1. **Vai trò từng màn hình:** Tổng quan = *điều khiển* (trả lời "cần làm gì hôm nay") ·
   Bảng = *thao tác lặp* (đây là nơi thời gian thực sự bị tiêu) · Chi tiết = *tập trung, ít
   đòn bẩy* · Cài đặt = *hiếm, chậm, cẩn thận*.
2. **Khoảng cách khán giả:** người ngồi 60–80cm, màn 24" → chữ thoải mái, mật độ cao ở bảng,
   cột số phải so sánh được theo chiều dọc.
3. **Nhiệt độ:** **bình tĩnh có thẩm quyền.** Không vui vẻ, không khí tráng, không gấp gáp.
   Giống một bàn phẳng lái tốt.
4. **Sức chứa:** Tổng quan phải đủ thông tin để ra quyết định duyệt/không duyệt mà không
   phải cuộn — nhưng không nhiều hơn một màn hình + một cú cuộn ngắn. Bảng: 8–10 dòng mỗi
   trang, cột < 8.
5. **Mẫu thị giác (visual motif):** **lỗ đục của tờ vé.** Đây là thứ mà chỉ một nền tảng bán vé
   mới có: đường đứt đứt đâm và mảnh vé ghi ngày-giờ. Mỗi hướng **phải hiện thực mẫu này theo
   cách riêng** — đường đứt đứt đâm làm nhịp chia, mảnh vé làm nơi đặt trạng thái, hoặc thời gian
   luôn đóng dấu như in trên vé. **Mỗi hướng phải viết một dòng "form đến từ đâu"** ở cuối file.

## 10. Ràng buộc kỹ thuật

- **Một file HTML duy nhất**, mở bằng `file://` — không CDN, không framework, không build.
  HTML + CSS thuần + JS thuần. Biểu đồ vẽ bằng SVG/CSS thuần.
- Chuyển màn hình bằng **JS state controller**, không reload, không router thật.
- Responsive: ≥1440 (thiết kế chính), 1024–1439, và 390 (mobile — sidebar thành sheet).
- Phải chạy sạch: **0 lỗi console**, 0 request mạng ngoài.
- Phím tắt tối thiểu: `⌘K/Ctrl+K` search · `G` rồi `1-4` đổi màn hình · `/` focus search ·
  `?` mở bảng phím tắt · `Esc` đóng lớp phủ. Hiện gọn ở chân trang trạng thái hoặc trong popover.

## 11. Cấu trúc bàn giao mỗi hướng

File: `design-demos/<tên>.html`. Bắt buộc có:
1. Cả 4 màn hình, chuyển được qua sidebar + phím tắt.
2. Bảng dữ liệu thật sự lọc/sắp xếp/phân trang/chọn nhiều/bulk được bằng JS thuần.
3. Form chi tiết có validation thật (bấm Lưu với ô rỗng → lỗi inline đỏ + thông báo).
4. Một **Tweak Panel** nhỏ góc phải cho đổi nhanh: Primary color · Font size · Border radius ·
   Density. Lưu vào `localStorage`. Đây là yêu cầu trực tiếp của user, bắt buộc có ở mọi hướng.
5. Dòng chân trang nhỏ: `Dữ liệu mô phỏng theo DTO thật · logo nháp — cần duyệt`.

## 12. Tiêu chí chọn

Ba hướng phải **khác nhau về bộ xương bố cục** (nhiều nhất một phần trùng): cách dựng
sidebar, cách phân vùng nội dung, hoặc cách table chiếm màn hình — **không được** hai hướng
chỉ khác màu/chữ. Cùng nội dung, cùng dữ liệu, cùng ràng buộc thư viện.
