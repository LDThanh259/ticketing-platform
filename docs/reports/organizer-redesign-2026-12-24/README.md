# Thiết kế lại Trung tâm ban tổ chức (Organizer Center V2)

Ngày: 24/12/2026 · Nguồn khảo sát: `https://www.vemoi.me` (tài khoản ban tổ chức, tổ chức "La Maritza Show", viewport 1440×900 và 637px)
Thiết kế: `design/ticketing.pen` → khung gốc **`24 · Ban tổ chức · Organizer Center V2`** · Ảnh xuất: [`images/`](images/)

## 1. Tóm tắt

| Màn | Mức thay đổi | API hiện tại đáp ứng | Ảnh |
|---|---|---|---|
| A · Sự kiện (danh sách) | **Lớn**: thẻ → bảng, tab trạng thái có số đếm, menu ⋯ theo hàng | **Một phần**: thiếu số đếm theo trạng thái, số vé bán/doanh thu trong list | [A](images/A-su-kien-desktop.png) |
| B · Workspace / Tổng quan | **Lớn**: bố cục 2 cột, cột "Sẵn sàng cho ngày diễn", gộp tab | **Một phần**: thiếu readiness, múi giờ sự kiện | [B](images/B-workspace-tong-quan.png) |
| C · Đơn hàng + ngăn chi tiết | **Lớn**: bảng + ngăn chi tiết, chip trạng thái, đối soát tiền | **Một phần**: thiếu lọc eventId/ngày, export, hoàn tiền, timeline | [C](images/C-don-hang-chi-tiet.png) |
| D · Workspace / Check-in | **Vừa**: số liệu trực tiếp, bảng cổng có bật/tắt, thêm cổng ngay trong bảng | **Gần đủ**: thiếu realtime lượt quét, giờ suất bị lệch | [D](images/D-workspace-check-in.png) |
| E · Sự kiện / Mobile | **Vừa**: thẻ gọn, chip cuộn ngang, nút tạo ở header | Như màn A | [E](images/E-su-kien-mobile.png) |
| F · Xác nhận hủy sự kiện | **Vừa**: dialog modal, nêu tác động, bắt buộc lý do | **Một phần**: thiếu preview tác động và trường lý do | [F](images/F-xac-nhan-huy.png) |
| G · Thành viên | **Lớn**: đưa vào shell tổ chức thay vì nhảy sang `/admin/orgs`; BTC chỉ gán vai trò, admin hệ thống thêm người | **Đủ**: members, roles, permissions theo tổ chức | [G](images/G-thanh-vien.png) |
| H · Tổng quan tổ chức | **Vừa**: 4 thẻ số liệu, bảng theo sự kiện có tab trạng thái và thanh check-in | **Đủ**: `/mine/overview` | [H](images/H-tong-quan-to-chuc.png) |
| I · Vé & check-in (tổ chức) | **Vừa**: bộ lọc sự kiện/trạng thái/tìm kiếm trên một hàng, bảng vé | **Đủ**: `/mine/attendees`; không có giờ check-in | [I](images/I-ve-check-in-to-chuc.png) |
| J · Workspace / Báo cáo | **Lớn**: bảng đối soát tiền, theo suất, bảng đơn tách phí | **Đủ**: `/reports/revenue` | [J](images/J-bao-cao.png) |
| K · Workspace / Khách tham dự | **Vừa**: lọc suất + trạng thái phân đoạn, bảng | **Gần đủ**: thiếu hạng vé và tìm kiếm | [K](images/K-khach-tham-du.png) |
| L · Workspace / Vé & giá | **Vừa**: bảng tồn kho có thanh đã bán | **Đủ**: `/inventory` | [L](images/L-ve-va-gia.png) |
| M · Workspace / Khuyến mãi | **Nhỏ**: trạng thái trống trung thực | **Chưa có** dịch vụ mã giảm giá | [M](images/M-khuyen-mai.png) |
| N · Địa điểm + tạo mới | **Vừa**: bảng, tìm kiếm, dialog tạo | **Đủ** | [N](images/N-dia-diem.png) · [N2](images/N2-tao-dia-diem.png) |
| O · Chi tiết địa điểm | **Vừa**: form 2 cột + ghi chú dùng chung/khóa | **Đủ** (409 → khóa) | [O](images/O-chi-tiet-dia-diem.png) |
| Thư viện thành phần | Mới: Organizer V2 / * | — | [Kit](images/00-thu-vien-thanh-phan.png) |

## 2. Hiện trạng: các vấn đề đã ghi nhận trên vemoi.me

| # | Vấn đề | Nơi gặp | Mức |
|---|---|---|---|
| H1 | Trộn ngôn ngữ trên cùng một màn: sidebar/tab tiếng Anh ("Overview", "Create event", "Tickets & pricing"), nội dung tiếng Việt ("Tài chính sự kiện", "Doanh thu gộp") | Mọi màn organizer | Cao |
| H2 | "Organization members" chuyển sang `/admin/orgs`: đổi sang giao diện sáng, sidebar admin khác, mất ngữ cảnh tổ chức | Sidebar → Organization members | Cao |
| H3 | Giờ không nhất quán: header ghi "10:00 PM", ô chọn suất ở Check-in ghi "15:00 31/12/2026" (UTC), Báo cáo lọc theo "(UTC)", Tổng quan có công tắc Device time/UTC | Workspace | Cao |
| H4 | Danh sách 47 sự kiện dạng thẻ lớn: mỗi thẻ cao khoảng 230px, chỉ thấy 3 sự kiện/màn, không phân trang, không có số vé bán hay doanh thu | `/my-events` | Cao |
| H5 | Nút "Hủy sự kiện" màu đỏ hiện trên mọi thẻ, ngang hàng với "Nhân bản" | `/my-events` | Cao |
| H6 | Hàng hành động của thẻ: icon và nhãn lệch cột (icon ở trái, nhãn ở giữa) | `/my-events` | Trung bình |
| H7 | "Tổng quan" trên thẻ sự kiện mở overview **danh mục** đã lọc (`/my-events/overview?eventId=`), không mở workspace sự kiện | `/my-events` | Trung bình |
| H8 | Trang Đơn hàng: tiêu đề lặp ("Vận hành / Đơn hàng & phát hành vé"), nút "Tải lại" xanh đậm như CTA chính, mỗi đơn là một thẻ lớn, chỉ có 1 bộ lọc trạng thái | `/my-events/orders` | Trung bình |
| H9 | "Settings" trong tab workspace chuyển hẳn sang `/edit/{id}`, rời workspace | Workspace | Trung bình |
| H10 | Bộ chọn tổ chức bị cắt chữ ("La Maritza Sh…") cạnh logo | Sidebar | Thấp |
| H11 | Biểu đồ 30 ngày toàn 0 vẫn vẽ trục và nhãn, không có trạng thái rỗng hướng dẫn | Workspace / Overview | Thấp |
| H12 | Tab "Promotions" là trang "sắp có" nhưng hiển thị ngang hàng với các tab thật | Workspace | Thấp |

## 3. Hệ thống thiết kế dùng chung

### 3.1 Token

Giữ nguyên bộ `tbx-*` (dark, accent `#00E676`) đang dùng cho trang người mua. Chỉ **bổ sung** những token còn thiếu cho màn quản trị dữ liệu dày, đặt tên theo ngữ nghĩa của `components/arc/foundation.css`:

| Token mới (.pen) | Giá trị | Tương ứng arc |
|---|---|---|
| `tbx-surface-muted` | `#26292C` | `--surface-muted` |
| `tbx-border-strong` | `#FFFFFF29` | `--border-strong` |
| `tbx-text-secondary` | `#C9CED6` | `--text-secondary` |
| `tbx-accent-subtle` | `#00E6761F` | `--accent-subtle` |
| `tbx-success` / `tbx-warning` / `tbx-danger` / `tbx-info` | `#5BE39A` / `#FFD166` / `#FF9C9C` / `#8EC5FF` | `--success` / `--warning` / `--danger` / `--info` |
| `tbx-*-subtle` (warning/danger/info) | cùng màu, alpha 12% | nền badge |
| `radius-control` / `radius-panel` | 10 / 14 | `--radius-control` / `--radius-panel` |
| `space-section` | 24 | `--space-8` |
| `font-mono` | JetBrains Mono | `--font-mono` (mã đơn, mã vé, số tiền, số đếm) |

`tbx-warning` và `tbx-danger` có cùng giá trị với `checkout-warning` và `checkout-error`, nên không sinh màu mới. Font: `font-ui` = Inter (= `--font-body`). Mã đơn/mã vé dùng JetBrains Mono.

**Khi code:** organizer layout đặt `data-theme="dark"` và gán `--accent: var(--tbx-accent)`, `--accent-subtle: var(--tbx-accent-subtle)` trong scope organizer, để component arc dùng đúng màu thương hiệu. Hiện arc chỉ được dùng trong admin (`admin/ui/arc.tsx`); các trang organizer tự dựng Tailwind riêng.

### 3.2 Component: .pen ↔ arc

| Component trong .pen | Module arc | Ghi chú |
|---|---|---|
| `Button / Primary`, `Button / Secondary` (có sẵn) | `arc/button` | Dùng lại, không tạo mới |
| `State / Loading`, `State / Empty`, `State / Error` (có sẵn) | `arc/skeleton`, `arc/empty-state` | Dùng lại |
| `Organizer V2 / Badge` (biến thể tone: success, warning, neutral, danger, info) | `arc/badge` | Một nguồn cho mọi nhãn trạng thái |
| `Organizer V2 / Tab / Active · Default · More` | `arc/tabs` | Tab tràn được gom vào nút ⋯ (theo Modern Web Guidance – tabs, chiến lược overflow menu) |
| `Organizer V2 / Field / Search · Select` | `arc/input`, `arc/select` | Phím tắt `/` để focus ô tìm |
| `Organizer V2 / Metric card` | `arc/metric-card` | Chỉ nhãn, số, ghi chú; thanh tiến độ chỉ bật khi số là một mục tiêu (vé đã bán / sức chứa) |
| `Organizer V2 / Pagination` | `arc/pagination` | |
| `Organizer V2 / Dialog / Xác nhận nguy hiểm` | `arc/dialog` | `<dialog>` + `showModal()`, autofocus ở nút an toàn |
| `Organizer V2 / Row action menu` | (mới, đề xuất thêm vào arc) | Popover menu, phím mũi tên |
| `Organizer V2 / Toast` | (mới) | |
| `Organizer V2 / Sidebar`, `Top bar`, `Nav item` | layout | Thay `OrganizerLayout` hiện tại |
| `Organizer V2 / Việc cần làm` | (mới) | Mục checklist có nút hành động |

## 3a. Lượt unslop (24/12/2026)

Bản thiết kế được rà lại bằng skill **unslop**. Skill do Damir Sokolovsky ([@heydamir](https://x.com/heydamir)) viết, giấy phép CC BY 4.0, lấy từ https://github.com/heydamir/unslop tại commit `7b01aa9`, và đã cài vào `.agents/skills/unslop`. Lượt rà kết hợp với Modern Web Guidance (các guide `color`, `typography`, `single-line-overflow`, `switch`).

**Mức đánh giá: slop nhẹ.** Bố cục, luồng và thứ tự các mục được giữ nguyên; chỉ sửa đúng những dấu hiệu tìm thấy.

**Định hướng**
- Sản phẩm: bàn điều hành giúp ban tổ chức bán vé và vận hành cửa soát vé.
- Tính cách: chính xác, điềm tĩnh, hơi "ca đêm".
- Thế giới: quầy vé, cổng soát vé, máy quét.
- Khoảnh khắc: đồng hồ đếm ngược + checklist sẵn sàng (B), số check-in theo cổng (D).
- Chữ ký: giờ sự kiện kèm múi giờ và mọi mã/số viết bằng mono.

| Lượt | Dấu hiệu tìm thấy | Đã sửa |
|---|---|---|
| Khoảng cách | gap 3, padding 3/18, radius 3/7 (79 chỗ) | Đưa về lưới 4: 4/16/20, radius 4/8 |
| Màu | Màu nhấn xanh dùng cho link, icon nav, nền mục đang chọn, chip lọc và thanh "đã bán" lặp ở từng hàng | Accent chỉ dành cho nút chính, tab/hàng đang chọn, công tắc, thanh sẵn sàng và đường 0 của biểu đồ. Link chuyển sang chữ chính; thanh "đã bán" chuyển sang màu trung tính |
| Thành phần | Badge trạng thái dạng pill tô nền màu | Badge nền trung tính, bo 6, chấm màu kèm chữ, nên trạng thái không chỉ dựa vào màu (WCAG 1.4.1) |
| Chữ | 181 chữ dùng weight 600–800, nhãn mục viết hoa giãn chữ, letter-spacing âm trên chữ nhỏ | Weight còn 400/500, chữ thường kiểu câu, letter-spacing 0; mã, tiền và số đếm dùng `font-mono` (56 chỗ) |
| Nội dung | Dấu chấm cuối nhãn/ghi chú ngắn | Bỏ dấu chấm cuối (7 chỗ); "Hủy sự kiện…" giữ dấu "…" vì mục này mở hộp thoại |
| Chi tiết | Thẻ số liệu có icon và thanh tiến độ trang trí | Bỏ icon; thanh tiến độ chỉ giữ ở thẻ "Vé đã bán / sức chứa". Mục nav đang chọn dùng bậc bề mặt và hairline thay cho nền xanh |
| Biểu đồ | Trạng thái rỗng vẽ 30 "cột ma" ngẫu nhiên, tức dữ liệu giả | Lưới mờ, nhãn trục mono và đường 0 màu nhấn; dữ liệu thật là 0 nên biểu đồ hiển thị đúng con số 0 |
| Hình ảnh, chuyển động | Không có gradient, glow hay emoji | Không thay đổi. Khi code: một đường cong `cubic-bezier(0.22,1,0.36,1)`, chỉ transition color/opacity/transform |

**Còn để ngỏ**
- Tên sự kiện viết hoa (ví dụ "ĐUA XE GO-KART CITY PARK") là dữ liệu thật của ban tổ chức, nên giữ nguyên.
- Pencil chưa hiển thị gạch chân link; khi code, link cần có gạch chân hoặc focus ring rõ, đủ tương phản 3:1.

### 3b. Rà bố cục sau unslop (24/12/2026)

| Phần | Vấn đề | Đã sửa |
|---|---|---|
| Điều hướng | Màn Đơn hàng và Thành viên sáng hai mục menu cùng lúc | Chỉ một mục đang chọn, cùng kiểu bậc bề mặt + hairline |
| Thẻ số liệu | Thẻ "Vé đã bán" cao hơn các thẻ khác, ghi chú tràn mép | Ghi chú xuống dòng trong thẻ, rút gọn nội dung, các thẻ cùng hàng cao bằng nhau (bội số 4) |
| Bảng | Cột số canh trái, tiêu đề lệch với giá trị | Cột vé, tiền, giữ chỗ, còn lại, lượt quét canh phải cả tiêu đề lẫn giá trị; cột chữ đứng sau có thêm 24px đệm |
| Tìm kiếm | Gợi ý dài làm ô tìm ở màn Đơn hàng xuống dòng | Gợi ý ngắn: "Tìm kiếm", "Mã đơn hoặc email", "Tên sự kiện hoặc địa điểm" |
| Nút chính | Hai đến ba nút xanh trên một màn | "Tạo sự kiện" chỉ là nút chính ở danh sách Sự kiện; trong workspace, "Chỉnh sửa" là nút chính ở tab Tổng quan, "Thêm cổng" ở tab Check-in |
| Ghi chú thiết kế | "Dữ liệu cổng là minh họa" nằm trong giao diện | Chuyển sang nhãn ngoài khung |
| Tổng quan | Biểu đồ trống có chữ đè lên lưới; nút "Sao chép liên kết" xuất hiện hai lần; hai trạng thái trống; checklist bị bóp chữ | Biểu đồ trống chỉ còn đường 0 và trục; bỏ nút trùng; khối "Đơn gần đây" chỉ hiện khi đã có đơn; mỗi dòng checklist bấm được cả dòng, có chevron ở cuối |
| Nội dung mẫu | Khoảng trống chết dưới bảng Sự kiện; phân trang hiện khi chỉ có một trang; tiêu đề ngăn chi tiết bị ngắt giữa chừng | Khung cao vừa nội dung; ẩn nút trang khi chỉ có một trang; tên sự kiện và suất (mono, kèm GMT+7) tách thành hai dòng |

## 4. Chi tiết thay đổi theo màn

### A · Sự kiện (danh sách): `/my-events`

**Bố cục:** sidebar tổ chức, top bar (breadcrumb, tìm kiếm toàn cục, nút "Tạo sự kiện"), tiêu đề kèm dòng tóm tắt ("47 sự kiện · 31 đang mở bán · 3 diễn trong 7 ngày tới"). Hàng tab trạng thái có số đếm, hàng bộ lọc (tìm, thời gian, địa điểm, sắp xếp), **bảng** 6 cột và phân trang.

**Hành vi:**
- Bấm vào hàng mở `/org/{orgId}/events/{eventId}` (workspace). Bỏ link "Tổng quan" sang overview danh mục (H7).
- Hành động phụ nằm trong menu ⋯: Chỉnh sửa, Sơ đồ chỗ ngồi, Trang công khai, Nhân bản, **Hủy sự kiện…** (tách riêng, màu nguy hiểm, mở dialog F) (H5).
- Bộ lọc ghi vào query string (`?status=&q=&sort=&page=`).
- Cột thời gian hiển thị theo **giờ sự kiện**, kèm số suất và nhãn GMT+7.
- Có công tắc xem dạng danh sách/lưới (lưới giữ poster cho ai cần).

| Dữ liệu cần | API | Trạng thái |
|---|---|---|
| Danh sách, lọc, sắp xếp, phân trang | `GET /api/catalog/events/mine?q&status&sort&page&pageSize` | ✅ Có |
| Số đếm theo trạng thái (Tất cả 47, Đang mở bán 31…) | — | ❌ Thiếu. Hiện phải gọi riêng `/mine/overview` (trả toàn bộ sự kiện, không phân trang) |
| Vé đã bán / sức chứa, doanh thu ròng cho từng hàng | `/mine/overview` có `TicketsIssued`, `GrossRevenueMinor`, `RefundedRevenueMinor`, **không có sức chứa** | ⚠️ Một phần, phải ghép 2 response |
| Trạng thái "Đang diễn", "Diễn hôm nay" | Suy ra từ `StartAt`/`EndAt` của suất | ⚠️ Cần múi giờ sự kiện |
| Nhân bản | `POST /api/objects/{objectType}/{id}/duplicate` | ✅ Có |
| Hủy | `POST /api/catalog/events/{id}/cancel` | ✅ Có (xem F) |

### B · Workspace sự kiện / Tổng quan: `/org/:orgId/events/:eventId`

**Bố cục:** header sự kiện (poster, tên, badge trạng thái, giờ sự kiện kèm múi giờ, địa điểm; nút Trang công khai, Sao chép liên kết, Chỉnh sửa). Tab: Tổng quan · Đơn hàng · Người tham dự · Vé & giá · Check-in · **Báo cáo & tài chính** (gộp 2 tab) · Nhóm · ⋯ (Khuyến mãi, Cài đặt). Thân trang chia 2 cột:
- Trái: 4 metric card, biểu đồ doanh số (trạng thái rỗng có nút sao chép liên kết), bảng loại vé (thêm cột "Mở bán đến" và cảnh báo khi sắp đóng bán).
- Phải (340px): **Sẵn sàng cho ngày diễn** (đếm ngược, 2/4 mục xong, mỗi mục có nút đi thẳng tới nơi xử lý) và **Đơn gần đây**.

**Hành vi:** bỏ công tắc Device time/UTC (H3); "Cài đặt" mở trong workspace (H9); tab chưa có tính năng chuyển vào ⋯ (H12).

| Dữ liệu cần | API | Trạng thái |
|---|---|---|
| Metric, bảng loại vé | `GET …/mine/{eventId}/overview`, `…/inventory` | ✅ |
| Biểu đồ | `…/reports/timeseries?range=` | ✅ (cần bucket theo múi giờ sự kiện) |
| Đơn gần đây | `…/orders/recent` | ✅ |
| Số cổng và nhân viên cho checklist | `…/checkin/summary` (gates, staff) | ✅ |
| Danh sách "sẵn sàng" (công khai, vé đang bán, cổng, nhân viên, sơ đồ đã gán) | — | ❌ Đề xuất `GET …/readiness` (P1), hoặc FE tự ghép từ 3 API trên |
| Múi giờ sự kiện | Event/Venue **không có trường timezone** | ❌ P0 |

### C · Đơn hàng: `/my-events/orders` (và tab Đơn hàng trong workspace)

**Bố cục:** chip trạng thái kèm số đếm (Chờ thanh toán, Đã thanh toán, **Thiếu vé**, Đã hoàn, Đã hủy/hết hạn), tìm theo mã đơn hoặc email, lọc theo sự kiện và khoảng ngày, nút Xuất CSV. Bảng gọn: Đơn · Sự kiện/người mua · Trạng thái · Vé · Số tiền. Bấm một hàng mở **ngăn chi tiết** bên phải (440px): người mua và thanh toán, **đối soát tiền** (tiền vé, phí nền tảng, VAT, phí cổng, số phải trả ban tổ chức), danh sách vé kèm trạng thái check-in, dòng thời gian, các hành động (Gửi lại email vé, Đối soát, ⋯ gồm Xác nhận thanh toán thủ công, Phát hành vé còn thiếu, Hoàn tiền).

**Hành vi:** ngăn chi tiết giữ nguyên danh sách bên trái và có URL riêng (`?order={id}`). Hành động "Phát hành vé còn thiếu" chỉ hiện khi đơn thiếu vé. Bỏ nút "Tải lại" nổi bật (H8): dữ liệu tự làm mới, giữ thao tác kéo để làm mới trên mobile.

| Dữ liệu / hành động | API | Trạng thái |
|---|---|---|
| Danh sách, tìm `q`, lọc `status`, phân trang | `GET /api/catalog/events/mine/orders?q&status&page&pageSize` | ✅ |
| Lọc theo `eventId`, `from`/`to` | — | ❌ Thêm query param (P1) |
| Số đếm theo trạng thái | — | ❌ Facet (P1) |
| Đối soát (phí nền tảng, VAT, phí cổng) | `OrganizerOrderDto` có `PlatformFeeMinor`, `VatOnFeeMinor`, `ProviderFeeMinor`, `BuyerTotalMinor` | ✅ |
| Danh sách vé của đơn, trạng thái check-in | — | ⚠️ Chưa có endpoint chi tiết đơn cho organizer. Đề xuất `GET /api/catalog/events/mine/orders/{orderId}` (P1) |
| Xác nhận thủ công / phát hành vé / đối soát | `POST …/orders/{id}/manual-payment`, `…/issue-tickets`, `…/reconcile-payment` | ✅ |
| Payout của đơn | `GET …/{orderId}/payout`, `…/payout/reconcile` | ✅ |
| Gửi lại email vé | — | ❌ P2 |
| Hoàn tiền (organizer khởi tạo) | — | ❌ P2 (hiện chỉ admin/payment xử lý) |
| Xuất CSV | — | ❌ P1: `GET …/orders/export?format=csv` dùng cùng bộ lọc |

### D · Workspace / Check-in

**Bố cục:** chọn suất (hiển thị **giờ sự kiện**, kèm "Mở cửa lúc 21:00 · còn 7 ngày"), 4 metric trực tiếp (đã check-in, cổng hoạt động, quét lỗi 7 ngày, quét trùng 7 ngày). Bảng cổng có công tắc bật/tắt và dòng **thêm cổng ngay trong bảng** (Enter để thêm, Esc để hủy). Cột phải: phân công nhân viên (chọn cổng ngay trên từng thành viên) và thẻ "Ứng dụng quét vé".

| Dữ liệu / hành động | API | Trạng thái |
|---|---|---|
| Danh sách suất | `GET /api/catalog/events/{id}/admission-shows` | ✅ (giờ trả UTC, cần timezone để hiển thị đúng; H3) |
| Cổng: liệt kê, tạo, bật/tắt | `/api/admission/internal/shows/{showId}/gates`, `…/gates/{gateId}/activate\|deactivate` | ✅ |
| Phân công, thu hồi | `/api/admission/internal/assignments`, `…/{id}/revoke` | ✅ |
| Thành viên có thể phân công | `/api/admission/internal/organizations/members` | ✅ |
| Lượt quét theo cổng, cập nhật trực tiếp | `…/checkin/summary` chỉ có tổng | ⚠️ Đề xuất thêm `byGate[]` và kênh realtime (SignalR/SSE: `shared/realtime` đã có hạ tầng) (P2) |

### E · Sự kiện / Mobile (390px)

Bảng chuyển thành thẻ xếp chồng qua container query (< 600px), theo Modern Web Guidance – responsive-table: giữ `<table>` ngữ nghĩa, ẩn `thead` và chèn nhãn cột. Header có nút menu (mở drawer sidebar), tên tổ chức dạng bộ chọn, nút "+" tạo sự kiện. Chip trạng thái cuộn ngang. API giống màn A.

### F · Xác nhận hủy sự kiện

Dialog modal `<dialog>` + `showModal()`: tiêu đề có tên sự kiện, nêu **số đơn đã thanh toán sẽ phải hoàn**, có ô lý do (gửi kèm email cho người mua). Focus mặc định ở nút "Giữ sự kiện". Nút "Hủy sự kiện" đặt ở vị trí cố định để không bị bấm nhầm hai lần.

| Cần | API | Trạng thái |
|---|---|---|
| Hủy | `POST /api/catalog/events/{id}/cancel` | ✅ |
| Xem trước tác động (số đơn, số vé, tổng tiền hoàn) | — | ❌ P1: `GET …/events/{id}/cancel-preview` |
| Lý do hủy, gửi thông báo cho người mua | Body hiện chưa có `reason` | ❌ P1: thêm `{ reason, notifyBuyers }` |

### G · Thành viên: `/my-events/members` (giữ trong shell)

**Luồng nghiệp vụ** (đối chiếu `AdminOrgsController` và `OrganizationReferencesController`):
- **Admin hệ thống** (`identity.organizations.manage.global`) thêm, tạm ngưng hoặc xoá thành viên khỏi tổ chức (`POST/PATCH/DELETE /api/v1/orgs/{orgId}/members`).
- **BTC** (`identity.roles.manage.org` trong tổ chức) chỉ xem danh sách thành viên, rồi gán hoặc gỡ vai trò tổ chức và quyền riêng cho từng người. BTC không thêm được người.

**Thiết kế:**
- Không có nút "Mời" hay "Thêm". Góc phải có dòng "Cần thêm người? Liên hệ quản trị viên hệ thống".
- Bảng gồm: thành viên, các vai trò (chip), trạng thái và nút "Phân quyền".
- Ngăn bên phải "Phân quyền · tên người" có hai phần:
  - **Vai trò**: vai trò đã gán, mỗi vai trò kèm mô tả việc được làm và nút "Gỡ"; chọn vai trò rồi bấm "Gán" để thêm.
  - **Quyền riêng** (nâng cao): cho phép hoặc từ chối ghi đè.
- Chân ngăn ghi rằng mọi thay đổi đều vào nhật ký tổ chức.

**Kiểm tra màn hiện tại trên vemoi.me (24/12/2026)**, chỉ mở xem, không lưu:
1. BTC bị đưa sang "Không gian quản trị" (`/admin/orgs`, giao diện sáng): mất sidebar của Trung tâm ban tổ chức, xuất hiện khái niệm admin như "Danh sách tổ chức", "Danh tính".
2. Ô chọn vai trò có "Khách hàng (customer)", do seed khai báo `customer` với phạm vi `organization` (`SeedCatalog.cs`). UI organizer lọc vai trò này đi; backend nên đổi seed về `global`.
3. Danh sách quyền riêng hiển thị mô tả tiếng Anh kỹ thuật ("Grant and revoke staff check-in assignments…"). Cần nhãn tiếng Việt theo nhóm (Sự kiện, Vé & check-in, Đơn hàng, Thành viên).
4. BTC tự gỡ được vai trò Chủ sở hữu hoặc Quản trị tổ chức của chính mình mà không có cảnh báo. Backend chỉ chặn trường hợp tổ chức mất chủ sở hữu cuối cùng. UI khoá nút "Gỡ" trên chính mình với hai vai trò này.

| Cần | API | Trạng thái |
|---|---|---|
| Liệt kê thành viên | `GET /api/v1/orgs/{orgId}/members` (`identity.users.read.org` hoặc `identity.roles.manage.org`) | ✅ |
| Vai trò và quyền có thể gán | `GET /api/v1/orgs/{orgId}/roles`, `GET /api/v1/orgs/{orgId}/permissions` | ✅ |
| Gán / gỡ vai trò | `GET/POST /members/{userId}/roles`, `DELETE /members/{userId}/roles/{roleId}` | ✅ |
| Quyền riêng cho phép / từ chối | `GET/POST /members/{userId}/permissions`, `DELETE …/{permissionId}` | ✅ |
| Thêm, tạm ngưng, xoá thành viên | `POST/PATCH/DELETE /members` | ✅ chỉ admin hệ thống, không hiện cho BTC |
| Nhãn tiếng Việt cho quyền | — | ⚠️ P2: thêm `displayName`/`group` vào `PermissionDto` hoặc bảng nhãn ở FE |

### H · Tổng quan tổ chức: `/my-events/overview`

- Bốn thẻ: Sự kiện (kèm số đã phát hành), Vé hiệu lực (kèm số đã thu hồi), Đã check-in (thanh tiến độ trên vé hiệu lực), Doanh thu sau hoàn (rút gọn "1,28 tỷ ₫", chú thích "chưa trừ phí"). Nhiều tiền tệ thì mỗi tiền tệ một dòng.
- Bảng "Theo sự kiện": tên + giờ suất (mono), trạng thái, vé, check-in `x / y` có thanh, đơn, doanh thu sau hoàn. Bấm hàng mở workspace sự kiện.
- Tab trạng thái và ô tìm kiếm lọc trên client vì `/mine/overview` đã trả toàn bộ sự kiện.

| Cần | API | Trạng thái |
|---|---|---|
| Số liệu toàn tổ chức và theo sự kiện | `GET /api/catalog/events/mine/overview` | ✅ |

### I · Vé & check-in (tổ chức): `/my-events/tickets`

- Ba thẻ số liệu lấy từ `/mine/overview` (ẩn nếu thiếu quyền báo cáo).
- Một hàng lọc: Sự kiện, Trạng thái, tìm mã vé hoặc email. Bảng: mã vé (mono), người nhận, sự kiện + giờ, ghế, phát hành, trạng thái, check-in.
- Cột check-in chỉ hiện "Đã vào"/"Chưa" vì API không trả giờ quét. Soát vé vẫn làm trong tab Check-in của từng sự kiện.

| Cần | API | Trạng thái |
|---|---|---|
| Vé toàn tổ chức, lọc và phân trang | `GET /api/catalog/events/mine/attendees?eventId&status&q&page&pageSize` | ✅ |
| Giờ check-in | — | ⚠️ P2: thêm `checkedInAt` vào `OrganizerAttendee` |

### J · Workspace / Báo cáo

- Panel "Doanh thu" dạng đối soát: người mua trả → tiền vé → phí nền tảng → phí cổng (badge đã/chưa đối soát) → đã hoàn → doanh thu sau hoàn → **BTC nhận** → trạng thái thanh toán cho BTC.
- Bảng "Theo suất diễn" và bảng "Đơn hàng" (tìm theo email, phân trang), mỗi đơn tách tiền vé, phí, phần BTC nhận.
- Biểu đồ check-in chuyển hẳn về tab Check-in để báo cáo chỉ nói về tiền.

| Cần | API | Trạng thái |
|---|---|---|
| Tổng hợp, theo suất, đơn | `GET /api/catalog/events/mine/{id}/reports/revenue?from&to&q&page&pageSize` | ✅ |

### K · Workspace / Khách tham dự

- Lọc suất diễn + phân đoạn trạng thái (Tất cả / Còn hiệu lực / Đã thu hồi). Phân đoạn **không** có số đếm vì API không trả.
- Bảng: mã vé, email người mua, suất, ghế, phát hành, trạng thái, check-in.

| Cần | API | Trạng thái |
|---|---|---|
| Vé theo sự kiện | `GET …/mine/{id}/attendees?showId&status&page&pageSize` | ✅ |
| Hạng vé, tìm theo mã/email | — | ⚠️ P2: thêm `ticketTypeName` và `q` |

### L · Workspace / Vé & giá

- Chọn suất diễn; bảng hạng vé: giá, đã bán / sức chứa (thanh), đang giữ, còn lại, khóa, khung mở bán, trạng thái. Thời điểm chụp tồn kho hiện ở góc phải cùng nút "Tải lại".
- Hạng vé chưa cấp tồn kho (`inventoryProvisioned=false`) hiện "—" ở các cột tồn kho. "Sửa hạng vé" dẫn sang trình chỉnh sửa sự kiện.

| Cần | API | Trạng thái |
|---|---|---|
| Tồn kho theo hạng vé | `GET …/mine/{id}/inventory` | ✅ |

### M · Workspace / Khuyến mãi

- Trạng thái trống nói thẳng là hệ thống chưa hỗ trợ mã giảm giá; không vẽ nút "Tạo mã" giả.

| Cần | API | Trạng thái |
|---|---|---|
| Mã khuyến mãi | — | ❌ P2: dịch vụ promotions (mã, % hoặc số tiền, hạn mức, hạng vé áp dụng) |

### N · Địa điểm: `/my-events/venues` (và dialog tạo)

- Nút chính duy nhất "Tạo địa điểm". Bảng: tên + địa chỉ, tỉnh/thành, nút "Sơ đồ mẫu" và nút sửa.
- Dialog tạo: chỉ tên bắt buộc; tỉnh, quận, phường, địa chỉ chi tiết tùy chọn.

| Cần | API | Trạng thái |
|---|---|---|
| Danh sách | `GET /api/catalog/venues/mine` | ✅ |
| Tạo | `POST /api/catalog/venues` (có `clientId` để thử lại an toàn) | ✅ |

### O · Chi tiết địa điểm: `/my-events/venues/:id`

- Form 2 cột, chân form có "Hoàn tác" và "Lưu thay đổi". Cột phải: ghi chú địa điểm dùng chung và trạng thái khóa.
- `PUT` trả 409 khi địa điểm đang dùng cho sự kiện mở bán: các ô chuyển chỉ đọc, lý do khóa hiện ở cột phải.

| Cần | API | Trạng thái |
|---|---|---|
| Đọc / cập nhật | `GET /api/catalog/venues/{id}`, `PUT /api/catalog/venues/{id}` | ✅ |

## 5. Đề xuất API (theo mức ưu tiên)

### P0: chặn hiển thị đúng
1. **Múi giờ sự kiện.** Thêm `timeZone` (IANA, ví dụ `Asia/Ho_Chi_Minh`) vào Venue, cho phép Event ghi đè, và trả về trong `EventDto`, `admission-shows`, các DTO báo cáo. Timeseries nhận `tz` để chia bucket theo ngày địa phương. Sửa H3 tận gốc; FE dùng `Intl.DateTimeFormat(…, { timeZone })`.

### P1: cần cho thiết kế mới
2. **Facet đếm trạng thái**: `GET /api/catalog/events/mine?…&include=facets` → `facets: { status: { published: 31, past: 16, … } }`. Áp dụng tương tự cho `/mine/orders`.
3. **Chỉ số trong danh sách sự kiện**: thêm `ticketsSold`, `capacity`, `netRevenueMinor`, `currency` vào item của `/events/mine` (hoặc `include=metrics`). Khi đó `/mine/overview` không phải trả toàn bộ sự kiện chưa phân trang nữa.
4. **Lọc đơn**: `/mine/orders` thêm `eventId`, `showId`, `from`, `to`, `paymentMethod`; thêm `GET /mine/orders/{orderId}` (vé, timeline) và `GET /mine/orders/export` (CSV, cùng bộ lọc, stream).
5. **Hủy có kiểm soát**: `GET /events/{id}/cancel-preview` → `{ paidOrders, tickets, refundTotalMinor, currency }`; `POST /events/{id}/cancel` nhận `{ reason, notifyBuyers }`, kèm `If-Match` (version) để chống hủy nhầm phiên bản.
6. **Readiness** (không bắt buộc): `GET /mine/{eventId}/readiness` → `[{ key: "gates", done: false, href }]` để FE không tự ghép logic nghiệp vụ.

### P2: nâng cao
7. Check-in theo cổng (`byGate[]`) và luồng realtime lượt quét.
8. Nhãn tiếng Việt và nhóm cho quyền tổ chức (`PermissionDto.displayName`, `group`); sửa seed `customer` về phạm vi `global`.
9. Gửi lại email vé; organizer khởi tạo hoàn tiền (có duyệt).
10. `OrganizerAttendee`: thêm `checkedInAt`, `ticketTypeName`; `/mine/{id}/attendees` nhận `q` (mã vé/email).
11. Dịch vụ mã khuyến mãi cho tab Khuyến mãi.

## 6. Lộ trình triển khai đề xuất

1. **Nền tảng (S):** bật arc trong organizer (theme dark + accent tbx), thêm token mới vào `shared/tokens.css`, dựng `Organizer V2 / Sidebar` và `Top bar`, thống nhất một ngôn ngữ (H1, H2, H10).
2. **Sự kiện + hủy (M):** bảng, menu hàng, dialog, bộ lọc trong URL. Dùng được ngay với API có sẵn (số đếm tạm lấy từ `/mine/overview`), sau đó chuyển sang facet khi P1-2/3 xong.
3. **Workspace (M):** bố cục 2 cột, gộp tab, readiness tự ghép từ API có sẵn. Hiển thị giờ đúng sau khi xong P0.
4. **Đơn hàng (M/L):** bảng và ngăn chi tiết với API có sẵn, sau đó thêm export, lọc và chi tiết đơn khi xong P1-4.
5. **Check-in, Thành viên (S/M).**

## 7. Kiểm tra đã làm và chưa làm

- Đã chụp và đối chiếu toàn bộ màn trên production bằng tài khoản ban tổ chức; không thao tác ghi (không tạo cổng, không hủy, không sửa).
- Thiết kế đã kiểm tra bằng ảnh chụp từng khung trong Pencil (layout, tràn chữ, vị trí menu và dialog).
- **Chưa** kiểm tra độ tương phản bằng công cụ đo; `tbx-muted` (`#9CA3AF`) trên `tbx-surface` cần đo lại khi code.
- Dữ liệu trong màn D (2 cổng, tên nhân viên) và G (Trần Minh, Lê Hà) là **minh họa**, đã ghi nhãn trên canvas. Sự kiện, đơn và mã vé lấy từ dữ liệu thật trên vemoi.me.
