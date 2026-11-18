# Đặc tả bộ dữ liệu demo ĐATN

## Mục tiêu và giới hạn

Bộ dữ liệu phục vụ trình diễn local Docker Compose theo hành trình khám phá sự kiện → xem sơ đồ → chọn vé → checkout sandbox → vé QR → check-in. Dữ liệu nội dung là hư cấu; không chứa khách hàng, thanh toán hoặc vé giả. Database đích duy nhất là `ticketing_dev`.

Seeder tạo catalog, map và inventory ban đầu. Hold, order, payment, ticket, QR và check-in phải do API/worker/provider nghiệp vụ phát sinh. Nếu đã có hold/order/ticket hoặc inventory đang Held/Sold ở một show demo, seeder từ chối làm mới để giữ audit trail; dùng database local mới nếu cần reset.

## Catalog và liên kết

| Entity | Số lượng | ID/quan hệ | Trạng thái và mục đích |
|---|---:|---|---|
| Venue | 3 | `a1100000-...-001/002/003` | Địa điểm hư cấu tại TP.HCM/Hà Nội; mỗi venue có map riêng |
| Map section | 7 | `b110...`, `b120...`, `b130...` | 3 section seated (Khán đài A/B, Tầng 1), 4 section GA (Fanpit, Sân khấu đứng, Cánh Đồng, VIP Stand) |
| Map row/seat | 15 hàng / 154 ghế | GUID ổn định dẫn xuất từ section + vị trí | Ghế đánh số active; inventory show 1/2 được map 1:1 với 82/72 ghế được bán |
| Map image/media | 3 ảnh nền + 3 banner | `a210...` và `f110...`/`f120...` | SVG hư cấu; file nằm trong Compose volume `media-data` |
| Map snapshot | 3 snapshot hiện hành | `a310...-021/022/023`, version 3 | Bất biến; show tham chiếu snapshot theo venue. Version 1/2 cũ được giữ nguyên |
| Event/show | 3 / 3 | `c110...-001/002/003` → `d110...-001/002/003` | Published, show Scheduled, ngày tương đối +14/+30/+45 ngày |
| Ticket type | 6 | `e110...-001` đến `...006` | Đêm Mộc: VIP 50 ghế + Standard 32 ghế + GA 400; Ngày Hội Công Nghệ: USD 9 × 72 ghế + USD 5 × GA 500; Sắc Màu: VND 350.000 × GA 1.500 |
| Ticket seat allocation | 154 | show + seat + ticket type | 82 allocation show 1 và 72 allocation show 2; không allocate ghế cho GA |
| Inventory unit/bucket | 154 / 3 | Tạo theo allocation / ticket type GA | Unit Available; bucket Sold=0, Held=0; capacity khớp hạng vé |

`Ngày Hội Công Nghệ Mở` dùng USD để có thể thử PayPal sandbox (USD 9 / USD 5); hai sự kiện còn lại hiển thị giá VND. Ngày và giờ được tính tương đối từ thời điểm chạy seed bằng UTC. Giá USD là số tiền sandbox nhỏ, không đại diện giá thị trường.

## Identity, giao dịch và vai trò

| Dữ liệu | Cách tạo | Trạng thái hiện tại |
|---|---|---|
| Organization FK | Tham chiếu organization active đã có trong local dev (`3a7f2b06-51df-447d-8332-69b3cce7ef78`) | Không sửa organization; tên hiển thị organizer trong event là nội dung demo |
| Organizer login | Đăng ký/tạo qua Identity API và gán quyền organizer theo luồng ứng dụng | Chưa provision; `OrganizerId` seed không phải credential đăng nhập |
| Identity | Customer demo | `datn-demo2@example.test` — đã đăng ký + xác nhận qua `POST /api/v1/account/register` và `confirm-email` (token lấy từ `outbox_messages` `identity.email_confirmation_requested`) | Đã provision qua API |
| Identity | Staff demo | `staff.demo@example.test` — cùng luồng đăng ký/xác nhận | Đã provision qua API |
| Customer | Tự đăng ký qua `POST /api/v1/account/register`, xác nhận email local theo hướng dẫn Identity | Dùng email `.test`, mật khẩu không ghi tài liệu |
| Staff/check-in operator | Quyền `admission.checkin.execute` + gate + `check_in_assignments` | `./scripts/demo-staff-provision.ps1` (chỉ ghi cấu hình, không ghi `check_ins`) |
| Hold/order | API `POST /api/booking/holds`, quote, rồi `POST /api/booking/orders` | Không seed SQL; đã chạy cho show 1 (VND) và show 2 (USD) |
| Payment | PayPal sandbox attempt; capture **chưa** chạy (thiếu sandbox buyer). Settle local bằng `POST /internal/payments/paypal/simulate-webhook` | Không ghi Paid bằng SQL; không gọi live provider; webhook mô phỏng phải ghi nhãn |
| Ticket/QR | Ticket issuance worker sau settlement | 3 vé `Issued` cho đơn USD; QR lấy từ endpoint chính thức |
| Check-in | API admission với tài khoản staff được phân quyền | Đã chạy: `200 accepted`, quét lại `409 TICKET_ALREADY_USED` |
| Fee policy | `fee_policies` v3 (`Active`, `["VND","USD"]`, 10%, min 0) | `./scripts/demo-fee-policy.ps1`; retire v2 (v2 chặn đơn USD) |
| Media | `media_assets` + object storage | Provider `MinIO`; seeder upload 6 SVG và ghi `StorageProvider='MinIO'` |

Local organization FK đang là dữ liệu fixture có sẵn, không phải organization hư cấu được tạo mới. Muốn demo đăng nhập organizer/staff hoàn chỉnh cần provision Identity qua API ở bước flow, không được hiểu từ việc catalog record tồn tại.

## Bất biến kiểm tra

- Mỗi seated ticket type có `SalesMode=Mapped`, `PlannedCapacity=Capacity`, section và allocation khớp số ghế.
- GA mapped vào section có `GaCapacity` lớn hơn hoặc bằng sellable capacity. GA được cấp một bucket riêng.
- Mỗi show có snapshot JSON đúng section, loại GA/seated, polygon và danh sách ghế; snapshot không được update/delete.
- Event USD phải tạo đơn USD; không thử PayPal với event VND.
- Seed có thể chạy lại khi chưa có giao dịch; ID demo riêng không trùng bộ seed cũ `a100/c100/d100/e100/f100`.
- Không sửa dữ liệu venue, event, media hoặc order ngoài tập GUID `a110/b110/c110/d110/e110/f110/f120/a210/a310` và các GUID ghế dẫn xuất.
- Chỉ **một** `fee_policies` row được `Active`; đổi policy phải retire policy cũ (script demo làm đúng việc này).
- Ảnh nền sơ đồ phải có `Visibility='PublicMapVersion'` + `PublicMapVersionId` trỏ đúng `map_versions` đã gán cho show.
- `run-demo-seed.ps1` ghi cả bản Local (`/media`) và MinIO; đổi `Media__StorageProvider` của API về `Local` vẫn đọc được ảnh.

## Tái lập

1. Khởi động Compose: `docker compose -f production/docker-compose.yml up -d --build`.
2. Chạy xem trước: `./scripts/run-demo-seed.ps1 -Check`.
3. Seed local: `./scripts/run-demo-seed.ps1`.
4. Fee policy USD: `./scripts/demo-fee-policy.ps1`.
5. Cấp phát staff/gate/assignment: `./scripts/demo-staff-provision.ps1 -Email staff.demo@example.test -ShowId d1100000-0000-0000-0000-000000000002 -GateCode A1`.
6. Kiểm tra listing, event và map bằng các URL trong [12-demo-flow.md](12-demo-flow.md).
7. Tạo identity và giao dịch bằng các API/luồng trong [12-demo-flow.md](12-demo-flow.md).
8. Chụp ảnh: `node scripts/capture_datn_demo.mjs` (xem [13-demo-capture.md](13-demo-capture.md)).

Script chạy SDK .NET 10 trong container, kết nối service `ticketing-postgres` trên network Compose và mount đúng volume media. Nó đọc cấu hình DB từ `production/.env` bị ignore (hoặc biến môi trường), không in credential. Seeder từ chối database khác `ticketing_dev`.

Nếu muốn reset catalog trước khi có giao dịch, chạy lại seeder. Nếu đã phát sinh hold/order/ticket, giữ nguyên audit trail và tạo database/stack local riêng sạch; `docker compose down -v` xóa toàn bộ dữ liệu của mọi module trong stack, chỉ dùng khi chủ động muốn xóa cả local DB/cache/broker/storage.

**Commit gợi ý:** `Seed local demo catalog, maps, and inventory safely`
