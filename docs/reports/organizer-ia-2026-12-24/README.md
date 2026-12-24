# Ban tổ chức: tách hai tầng điều hướng (V3), 24/12/2026

Thiết kế nằm trong `design/ticketing.pen`, ở frame **25 · Ban tổ chức · Điều hướng 2 tầng V3**. Frame này đặt bên phải nhóm 24 (Organizer Center V2). Báo cáo chỉ đề xuất thiết kế, chưa sửa code.

## 1. Vì sao giao diện hiện tại khó hiểu

Các vấn đề dưới đây ghi lại khi xem UI thật ở 1440×900, đăng nhập bằng tài khoản ban tổ chức.

| # | Vấn đề | Chỗ gây ra |
|---|---|---|
| 1 | Khi vào một sự kiện, màn hình có hai menu cùng lúc: sidebar của tổ chức (mục "Sự kiện" vẫn sáng) và 10 tab ngang của sự kiện. Người dùng không biết mình đang ở tầng nào. | `EventWorkspace.tsx` render trong `OrganizerLayout activeItem="events"` |
| 2 | Nhiều tên mục trùng nhau giữa hai tầng nhưng mở ra màn khác nhau: Tổng quan, Đơn hàng, Vé & check-in / Check-in, Thành viên / Team. | `NAV_ITEMS` và `TABS` |
| 3 | Ở trang "Vé & check-in", nút "Mở check-in" trên mỗi dòng nhảy thẳng vào `/org/:orgId/events/:eventId/checkin` mà không báo trước. Thông tin sự kiện và cả dãy mục quản lý đột nhiên hiện ra. | `OrganizerTicketsManagementPage` |
| 4 | 10 tab ngang nằm ngang hàng, không chia nhóm. Có cả tab chưa có tính năng (Khuyến mãi). | `EventWorkspace.tsx` TABS |
| 5 | Lẫn ngôn ngữ: sidebar tiếng Anh (Overview, Tickets & check-in) nhưng nội dung tiếng Việt. | i18n của `OrganizerLayout` |

![Bản đồ điều hướng](img/02-ban-do-dieu-huong.png)

## 2. Cấu trúc mới

Quy tắc: mỗi việc chỉ nằm ở đúng một tầng.

![Hai sidebar](img/01-sidebar-2-tang.png)

### Tầng 1: Tổ chức (`Organizer V3 / Sidebar / Tổ chức`)

Đầu sidebar là bộ chọn tổ chức. Menu chia nhóm như sau:

- **Tổng quan**: số liệu chung của cả tổ chức.
- **Sự kiện**: danh sách sự kiện, là cửa vào Tầng 2.
- **Bán hàng · mọi sự kiện**
  - **Đơn hàng**: tra cứu, lọc, xuất CSV.
  - **Tra cứu vé**: đổi tên từ "Vé & check-in"; chỉ dùng để xem.
- **Tài nguyên dùng chung**
  - **Địa điểm & sơ đồ**
  - **Thành viên & quyền**

### Tầng 2: Một sự kiện (`Organizer V3 / Sidebar / Sự kiện`)

Đầu sidebar có ba phần:

- Liên kết "← Tất cả sự kiện · {tổ chức}".
- Thẻ sự kiện: poster, tên, giờ theo múi giờ sự kiện, trạng thái. Bấm vào thẻ để đổi sang sự kiện khác.
- Menu chia nhóm, thay cho 10 tab ngang:

| Nhóm | Mục | Route hiện tại |
|---|---|---|
| — | Tổng quan sự kiện | `index` |
| Bán vé | Hạng vé & giá | `tickets` |
| | Khuyến mãi | `promotions` (ẩn cho tới khi có tính năng) |
| | Đơn hàng | `orders` |
| Ngày diễn | Khách tham dự | `attendees` |
| | Check-in & cổng | `checkin` |
| | Sơ đồ chỗ ngồi | `/my-events/:eventId/map`, nên chuyển vào `/org/:orgId/events/:eventId/map` |
| Kết quả | Báo cáo | `reports` |
| | Tài chính & đối soát | `finance` |
| Thiết lập | Thông tin sự kiện | `settings` (tóm tắt); nút "Chỉnh sửa" mở `/edit/:id` hiện có |
| | Nhân sự sự kiện | `team` |

Phần đầu mỗi màn trong sự kiện chỉ gồm tiêu đề của mục và một dòng mô tả. Tên sự kiện đã có ở sidebar và breadcrumb (Tổ chức / Sự kiện / Mục) nên không nhắc lại.

## 3. Các màn đã vẽ

| Mã | Frame | Ảnh |
|---|---|---|
| A | `OC V3 / Tổ chức / Sự kiện` | ![](img/03-to-chuc-su-kien.png) |
| B | `OC V3 / Tổ chức / Tra cứu vé`: bấm một dòng mở ngăn chi tiết ngay tại chỗ, không đổi trang. Muốn vào sự kiện thì bấm nút "Mở trong sự kiện · Khách tham dự →". | ![](img/04-to-chuc-tra-cuu-ve.png) |
| C | `OC V3 / Sự kiện / Tổng quan` | ![](img/05-su-kien-tong-quan.png) |
| D | `OC V3 / Sự kiện / Khách tham dự` | ![](img/06-su-kien-khach-tham-du.png) |
| E | `OC V3 / Sự kiện / Check-in & cổng` | ![](img/07-su-kien-checkin.png) |
| F | `Luồng chuyển tầng`: vào sự kiện, đi từ tra cứu vé sang sự kiện, đổi sự kiện, quay lại tổ chức | ![](img/08-luong-chuyen-tang.png) |
| G | `OC V3 / Sự kiện / Đơn hàng`: chỉ hiện đơn của sự kiện này. Cột "Sự kiện" đổi thành "Suất", ngăn chi tiết đơn giữ nguyên. | ![](img/09-su-kien-don-hang.png) |
| H | `OC V3 / Sự kiện / Báo cáo`: bỏ poster và các nút ở đầu trang; ghi chú check-in trỏ sang mục "Check-in & cổng". | ![](img/10-su-kien-bao-cao.png) |
| I | `OC V3 / Sự kiện / Thông tin sự kiện`: chỉ là trang tóm tắt nội dung, thời gian & địa điểm. Nút "Chỉnh sửa" mở trình tạo/sửa sự kiện hiện có. Cột phải có trạng thái, ảnh bìa và vùng nguy hiểm "Hủy sự kiện…" (mở hộp xem trước hoàn tiền). | ![](img/11-su-kien-thong-tin.png) |

### Mobile (390×844)

| Mã | Frame | Ảnh |
|---|---|---|
| J1 | `OC V3 / Mobile / Tổ chức · Menu mở`: nút menu mở sidebar tổ chức dạng ngăn trượt. | ![](img/12-mobile-menu-to-chuc.png) |
| J2 | `OC V3 / Mobile / Sự kiện · Tổng quan` | ![](img/13-mobile-su-kien-tong-quan.png) |
| J3 | `OC V3 / Mobile / Sự kiện · Chọn mục`: bottom sheet liệt kê 11 mục theo nhóm. | ![](img/14-mobile-chon-muc.png) |
| J4 | `OC V3 / Mobile / Sự kiện · Đổi sự kiện`: bottom sheet chọn sự kiện khác, giữ nguyên mục đang xem; cuối sheet có "← Tất cả sự kiện". | ![](img/15-mobile-doi-su-kien.png) |

Ở tầng sự kiện trên mobile, header có nút "←" (về danh sách sự kiện), tên và trạng thái sự kiện, cùng nút đổi sự kiện. Ngay dưới header là ô "Chọn mục". Mobile không dùng hamburger cho tầng sự kiện, để người dùng không nhầm hai menu.

## 4. Phạm vi giữ nguyên

- **Tạo sự kiện** (`/create`) và **chỉnh sửa sự kiện** (`/edit/:id`) vẫn dùng `CreateEventPage` như hiện tại. Thiết kế V3 không đổi giao diện, các bước hay hành vi của trình tạo.
- Nút "Tạo sự kiện" trên top bar và trong danh sách sự kiện vẫn đi tới `/create`.
- Việc thiết kế lại trình tạo sự kiện để quyết định sau.

## 5. Kiểu chữ

Màn khách hiển thị bằng Inter, không dùng font mono. Để đồng bộ, các màn V3 đổi như sau:

- Bỏ JetBrains Mono cho số, ngày và mã; tất cả dùng `$font-ui` (Inter). Khi code, dùng `font-variant-numeric: tabular-nums` cho cột số thay cho `.oc-mono`.
- Cỡ chữ từ 20 trở lên dùng đậm 700. Cỡ 15–18 đổi từ 500 sang 600, theo thang chữ của màn khách (28/22/20 · 700, 13–16 · 600).

## 6. Quy tắc hành vi

1. Khi vào một sự kiện, sidebar đổi hẳn sang menu sự kiện. Không dùng tab ngang cho điều hướng chính.
2. Mọi liên kết từ Tầng 1 vào một sự kiện đều ghi rõ "Mở trong sự kiện →". Ở Tầng 1 không có nút nào đưa người dùng sang sự kiện mà không báo trước.
3. Khi đổi sang sự kiện khác, giữ nguyên mục đang xem. Khi quay lại danh sách sự kiện, giữ bộ lọc trước đó.
4. Mục chưa có tính năng thì không đưa vào menu.
5. Khung và nội dung dùng cùng một ngôn ngữ.

## 7. Ảnh hưởng tới frontend và API

- **`OrganizerLayout.tsx`**
  - Thêm prop `variant: 'org' | 'event'`. Với `event`, layout nhận `event` để vẽ thẻ sự kiện.
  - `NAV_ITEMS` chia thành nhóm có tiêu đề.
  - Đổi `tickets` thành "Tra cứu vé".
  - Thống nhất i18n cho khung.
- **`EventWorkspace.tsx`**
  - Bỏ dãy `TABS` ngang. Mảng `TABS` chuyển thành nhóm nav của sidebar sự kiện.
  - Header rút gọn thành tiêu đề mục và breadcrumb.
- **`OrganizerTicketsManagementPage`**
  - Bỏ nút "Mở check-in" trên dòng.
  - Thêm ngăn chi tiết vé, có nút sang `/org/:orgId/events/:eventId/attendees?q={mã vé}`.
- **Bộ chọn sự kiện**
  - Dùng lại `getMyEventsPaged` (có sẵn).
  - Khi đổi sự kiện, giữ đoạn route con.
- **`organizer.css`**: `.oc-mono` chuyển sang Inter + `tabular-nums`; tiêu đề lớn dùng `font-weight: 700`.
- **Routes**: chuyển sơ đồ `/my-events/:eventId/map` vào trong workspace sự kiện. Route cũ giữ redirect.
- **API**: không cần endpoint mới.
  - Ngăn chi tiết vé dùng dữ liệu đã có trong danh sách.
  - Đếm số đơn chờ xử lý trên mục nav "Đơn hàng" dùng facets của orders (đã có).
