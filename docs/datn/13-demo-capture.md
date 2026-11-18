# Checklist ảnh báo cáo từ dataset demo

Ảnh chụp từ Docker Compose thật, dùng đúng event IDs trong [đặc tả dataset](11-demo-data-plan.md). Không dùng mock khi route/điều kiện thiếu. Không để lộ email thật, cookie, QR token, payment reference, PayPal account hoặc secret.

| Ảnh | Route | Vai trò | Bản ghi / điều kiện | Trạng thái cần thấy | File |
|---|---|---|---|---|---|
| Trang chủ | `/` | Khách chưa đăng nhập | 3 event Published | Banner hư cấu, mục sự kiện nổi bật | ✅ `datn-01-home.png` |
| Danh mục | `/catalog` | Khách | categories `live-music`, `workshop`, `festival-market` | Lọc/tìm thấy đủ bộ demo | ✅ `datn-02-catalog.png` |
| Chi tiết Đêm Mộc | `/event/c1100000-0000-0000-0000-000000000001` | Khách | Event VND, show 1 | Venue, lịch diễn, 3 hạng vé và banner | ✅ `datn-03-event-detail.png` |
| Chọn ghế Đêm Mộc | `/event/c1100000-0000-0000-0000-000000000001/booking` | Khách | show 1, 82 units + 1 GA bucket | Sơ đồ + "Khán đài A · 1.200.000 ₫", không lỗi tải tồn | ✅ `datn-04-booking-seat.png` |
| Chi tiết PayPal | `/event/c1100000-0000-0000-0000-000000000002` | Khách | Event USD | Giá hiển thị USD 9 / USD 5 | ✅ `datn-05-event-usd.png` |
| Ví vé | `/account/tickets` | Customer demo | Order USD đã `Paid`, 3 vé `Issued` | Danh sách vé thuộc tài khoản demo | ✅ `datn-06-tickets.png` |
| Vé/QR | `/account/tickets/{ticketId}/qr` | Customer demo | Vé `Issued` | QR vẽ trên `<canvas>` | ⚠️ `datn-07-ticket-qr.png` — **che QR trước khi công bố** |
| Thanh toán sandbox | Approval URL PayPal sandbox | Khách | Attempt bắt đầu `Pending`, có `providerReference` | Trang đăng nhập/tiếp tục PayPal sandbox; chưa có buyer approval | ✅ `datn-08-paypal-sandbox.png` |
| Cổng quét | `/scanner` | Staff demo có assignment | Gate A1 + `admission.checkin.execute` | Màn hình quét, ca đang quét | ✅ `datn-09-scanner.png` |

## Cách chụp lại

```powershell
# Playwright cục bộ (không thêm dependency vào repo)
$dir = "$env:TEMP\pwcap"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
Push-Location $dir; npm init -y | Out-Null; npm i playwright@1.49.1 | Out-Null; npx playwright install chromium | Out-Null; Pop-Location

$env:PLAYWRIGHT_MODULE = "$dir\node_modules\playwright\index.mjs"
node scripts/capture_datn_demo.mjs
```

Script tự đăng nhập bằng UI (không export cookie), ghi vào `docs/datn/screenshots/`, viewport 1440×1000, `fullPage`.

Biến môi trường:

| Biến | Ý nghĩa |
|---|---|
| `PLAYWRIGHT_MODULE` | Đường dẫn `playwright/index.mjs` đã cài ở thư mục tạm (bắt buộc) |
| `CAPTURE_BASE_URL` | Mặc định `http://localhost:3000` |
| `CAPTURE_TICKET_ID` | Vé dùng cho ảnh QR; nếu bỏ trống thì script bỏ qua ảnh QR |
| `CAPTURE_PAYPAL_APPROVAL_URL` | Nếu đặt, script mở approval URL sandbox và chụp `datn-08-*` (không đăng nhập) |
| `CAPTURE_CUSTOMER_PASSWORD` | Mật khẩu customer demo; đọc từ ignored `production/.env` hoặc secret store, không lưu trong script |
| `CAPTURE_STAFF_PASSWORD` | Mật khẩu staff demo; đọc từ ignored `production/.env` hoặc secret store, không lưu trong script |

## Lưu ý khi đưa ảnh vào báo cáo

- `datn-07-ticket-qr.png` chứa QR thật của vé demo: phải che vùng QR hoặc chỉ dùng trong phụ lục nội bộ. QR là token ES256 có `tokenVersion`, hết hiệu lực theo chính sách của Admission.
- `datn-08-paypal-sandbox.png` là trang sandbox, **không** phải bằng chứng đã capture tiền. Chú thích ảnh phải ghi "PayPal sandbox — chưa approve".
- Không chụp màn hình chứa cookie, `XSRF-TOKEN`, `Idempotency-Key` hoặc URL presigned MinIO (chứa chữ ký).

**Commit gợi ý:** `Define report screenshot routes for demo dataset`
