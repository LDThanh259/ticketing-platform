# Hướng dẫn chạy hành trình demo local

## Môi trường

- Frontend: http://localhost:3000
- API: http://localhost:5000 (`/health/ready` phải trả `success=true`)
- Swagger: http://localhost:5000/swagger
- PostgreSQL chỉ local Compose: service `ticketing-postgres`, database `ticketing_dev`
- Seed: [run-demo-seed.ps1](../../scripts/run-demo-seed.ps1)

Khởi động và nạp lại catalog:

```powershell
docker compose -f production/docker-compose.yml up -d --build
./scripts/run-demo-seed.ps1 -Check
./scripts/run-demo-seed.ps1
```

Seed ghi `media_assets.StorageProvider = "MinIO"` và upload 6 file SVG (3 banner + 3 ảnh nền sơ đồ) lên bucket `ticketing-media`, khớp `Media__StorageProvider=MinIO` của Compose. Các bước kiểm chứng media:

```powershell
curl.exe -s -o NUL -w "%{http_code} %{redirect_url}`n" http://127.0.0.1:5000/api/media/f1100000-0000-0000-0000-000000000001/download
curl.exe -s -L -o banner.svg -w "%{http_code} %{content_type} %{size_download}`n" http://127.0.0.1:5000/api/media/f1100000-0000-0000-0000-000000000001/download
```

Kỳ vọng: `302` sang URL presigned `http://127.0.0.1:9000/ticketing-media/demo/...svg`, sau đó `200 image/svg+xml` với đúng `size_download` (banner 873/829/853 B, ảnh nền 1303 B).

Ảnh nền sơ đồ phải mang `Visibility = 'PublicMapVersion'` và `PublicMapVersionId` trùng `map_versions` đã gán cho show, nếu không `MediaService.IsPublicCatalogImageAsync` từ chối đọc ẩn danh và ảnh nền sẽ 404.

## URL catalog và map

| Kịch bản | Event | Show | URL |
|---|---|---|---|
| Ghế đánh số + GA, VND | Đêm Mộc: Giai Điệu Thành Phố (`c1100000-0000-0000-0000-000000000001`) | `d1100000-0000-0000-0000-000000000001` | `http://localhost:3000/event/c1100000-0000-0000-0000-000000000001` |
| PayPal sandbox, USD | Ngày Hội Công Nghệ Mở (`c1100000-0000-0000-0000-000000000002`) | `d1100000-0000-0000-0000-000000000002` | `http://localhost:3000/event/c1100000-0000-0000-0000-000000000002` |
| GA lễ hội | Sắc Màu Cuối Tuần (`c1100000-0000-0000-0000-000000000003`) | `d1100000-0000-0000-0000-000000000003` | `http://localhost:3000/event/c1100000-0000-0000-0000-000000000003` |

Public API để đối chiếu:

```text
GET http://localhost:5000/api/catalog/events?page=1&pageSize=100
GET http://localhost:5000/api/catalog/events/{eventId}
GET http://localhost:5000/api/catalog/shows/{showId}/map
GET http://localhost:5000/api/inventory/shows/{showId}/availability
```

Chọn show 2 cho PayPal: currency USD, hạng vé ghế USD 9 hoặc GA USD 5. Không dùng sự kiện VND cho PayPal; provider không hỗ trợ currency đó.

### Fee policy cho đơn USD (bắt buộc trước khi checkout)

`fee_policies` v2 (`MinimumFeeMinor = 10000` cho cả `["VND","USD"]`) làm mọi đơn USD 5–19 USD (500–1900 minor) bị từ chối `FEE_EXCEEDS_TICKET_SUBTOTAL` — `GetActiveForCurrencyAsync` chỉ nhận **đúng một** policy `Active` nên không thể đặt thêm policy USD song song. Chạy script demo để phát hành v3 (`Active`, `["VND","USD"]`, 10%, `MinimumFeeMinor = 0`) và retire policy cũ:

```powershell
./scripts/demo-fee-policy.ps1 -Check
./scripts/demo-fee-policy.ps1
```

Script idempotent (một policy Active duy nhất, đúng `Version = 3`) và không chạm `orders`/`holds` — đơn cũ giữ snapshot `FeePolicyId` + `FeePolicyVersion`.

## Identity và booking

1. Tạo customer bằng form đăng ký trên frontend hoặc `POST /api/v1/account/register`; sử dụng tên, email `*.test` và thông tin liên hệ hư cấu. Không dùng dữ liệu cá nhân thật.
2. Xác nhận email bằng flow local của Identity. Nếu môi trường dùng email sink, lấy link xác nhận từ sink; không bật bypass xác nhận ở production.
3. Đăng nhập qua `http://localhost:3000` để cookie/session same-origin hoạt động.
4. Chọn một ghế/hạng vé trên show 2 hoặc số lượng GA. Ứng dụng gọi `POST /api/booking/holds`, sau đó `GET /api/booking/holds/{holdId}/quote`.
5. Tạo đơn bằng `POST /api/booking/orders` từ hold còn hạn. Đơn phải do endpoint tạo, không update bảng orders/holds.

API booking được bảo vệ bởi session/CSRF và có contract đầy đủ trong Swagger/source; khi gọi bằng script, giữ CSRF token và cookie của chính tài khoản demo. Không chụp hoặc log token/cookie.

### Ghi chú vận hành đã kiểm chứng

| Chủ đề | Nội dung |
|---|---|
| Bản ghi đăng nhập | `POST /api/v1/account/login` chỉ set cookie `ticketing_auth`; phiên API (`ticketing_session`) do `GET /auth/login` → OIDC → `/auth/callback` tạo. Thiếu bước OIDC thì mọi request API trả 401 dù login trả 200. |
| Redirect OIDC | `AuthServer:AllowedRedirectUris` chỉ nhận `http://localhost:3000/auth/callback`. Gọi `http://localhost:5000/auth/login` sẽ nhận `400 invalid_request` với `error_description` "redirect_uri is not valid" (ID2043); phải vào qua cổng frontend `:3000`. |
| Giới hạn 1 hold/show | `POST /api/booking/holds` trả `409 ACTIVE_HOLD_EXISTS` kèm `existingHoldId` nếu show còn hold sống; phải `DELETE /api/booking/holds/{id}` trước khi tạo hold mới. |
| `Idempotency-Key` | Bắt buộc với `POST /holds`, `POST /orders`, `POST /payments/paypal/attempts` (1..255 ký tự). Thiếu là `400 invalid_idempotency_key`. |
| Tài khoản demo | `datn-demo2@example.test` (customer) và `staff.demo@example.test` (staff) — mật khẩu không ghi trong tài liệu. |

## Thanh toán PayPal sandbox, phát hành vé và QR

1. Cấu hình client ID/secret **sandbox** trong ignored `production/.env` theo tên biến đang dùng ở `production/docker-compose.yml`; tuyệt đối không commit hoặc in giá trị secret.
2. Từ đơn USD `PendingPayment`, tạo attempt bằng `POST /api/payments/paypal/attempts` (kèm `Idempotency-Key`, body `{"orderId": "..."}`). Sandbox trả `providerReference` + `redirectUrl` dạng `https://www.sandbox.paypal.com/checkoutnow?token=...`.
3. Hoàn tất approve/capture bằng UI/provider và endpoint tương ứng. Chỉ coi thanh toán thành công khi API xác minh provider/webhook và order chuyển `Paid`.
4. Chờ `ticketing-ticket-issuance-worker` xử lý. Kiểm tra ví vé qua UI hoặc `GET /api/v1/me/tickets`; lấy QR từ `GET /api/v1/me/tickets/{ticketId}/qr`.
5. Nếu sandbox credential, callback public/local tunnel hoặc worker không sẵn sàng, dừng tại điểm đó và ghi lỗi/điều kiện; không giả trạng thái Paid/Issued và không dùng webhook mô phỏng để làm bằng chứng PayPal thật.

### Ranh giới của lần chạy local (đọc kỹ trước khi trích dẫn)

- **Không có bước buyer approve thật.** Local không có tài khoản sandbox buyer, nên attempt dừng ở `Pending` với approval URL đã được sandbox cấp. Không có capture PayPal nào được thực hiện.
- **Bước settle là mô phỏng có chủ đích.** `POST /internal/payments/paypal/simulate-webhook` (chỉ loopback, chỉ non-prod, cần `Payment:SimulateWebhook:Key`) bỏ qua xác minh chữ ký rồi gọi đúng `IPaymentSettlementService.ApplyVerifiedPaymentSuccessAsync`. Nó **không** thay thế bằng chứng PayPal thật và không được ghi như "đã capture".
- **`Payment:LoadTestStub` không dùng được cho mục đích này:** `LoadTestPaymentProvider` giữ mọi thao tác tiền ở `Pending` (`ProviderName` vẫn báo `PayPal`), nên không bao giờ sinh `Paid`/vé.
- Vì vậy ảnh/dữ liệu vé-QR-check-in là bằng chứng cho **luồng nghiệp vụ nội bộ** (hold → order → settlement → issuance → admission), không phải bằng chứng tích hợp cổng thanh toán.

## Check-in

1. Tạo staff demo bằng luồng Identity/organization thật, chỉ cấp permission admission cần thiết.
2. Tạo/configure gate và phân công staff cho show qua API vận hành theo nhóm UC14. Ở local chưa có admin có password/MFA nên bước này dùng `./scripts/demo-staff-provision.ps1` (chỉ ghi `identity.user_permissions`, `gates`, `check_in_assignments`; **không** ghi `check_ins`).
3. Đăng nhập bằng staff, quét QR của vé đã phát hành qua giao diện check-in hoặc `POST /api/admission/check-ins` (body `{showId, gateId, qrToken}`, header `Idempotency-Key`, `X-Scanner-Device-Id`).
4. Xác nhận kết quả check-in từ response/UI và trạng thái server; không sửa ticket/check-in trực tiếp trong database.

```powershell
./scripts/demo-staff-provision.ps1 -Email staff.demo@example.test `
    -ShowId d1100000-0000-0000-0000-000000000002 -GateCode A1
```

Kết quả kỳ vọng khi quét đúng: `200` với `result: "accepted"`, `seatLabel`, `checkedInAt`. Quét lại cùng vé với `Idempotency-Key` mới: `409 TICKET_ALREADY_USED` kèm `firstCheckedInAt`.

## Reset an toàn

- Chưa có giao dịch: chạy lại `./scripts/run-demo-seed.ps1`; script thay đúng GUID của bộ demo và giữ nguyên snapshot map cũ bất biến.
- Đã có hold/order/payment/ticket/check-in (bộ demo hiện tại **đã có**): không chạy lại `run-demo-seed.ps1` — guard `ProtectedSeedDataSql` sẽ từ chối với thông báo "không thể thay seed" và trả exit code 3. Dùng database Compose local riêng sạch hoặc `docker compose -f production/docker-compose.yml down -v` rồi dựng lại. Lệnh `down -v` xóa tất cả dữ liệu local của stack, không chỉ data demo.
- Sau khi dựng lại: `run-demo-seed.ps1` → `demo-fee-policy.ps1` → `demo-staff-provision.ps1`.
- Không dùng script `--exec` để chỉnh trạng thái giao dịch.

## Trạng thái kiểm tra tại lần cập nhật tài liệu

| Bước | Kết quả |
|---|---|
| Compose `/health/ready` | Đạt (11 container `Up`, API/MinIO/Postgres/RabbitMQ/Redis healthy) |
| Public event listing | Đạt; trả 3 event demo |
| Public show map | Đạt cho 3 show; version 3, sections/rows/seats khớp snapshot (50+32+500, 72+800, 2000+60) |
| Seat inventory | Đạt: 82 + 72 units; GA buckets cho 3 show |
| Media banner/ảnh nền | Đạt: `302` sang presigned MinIO, `200 image/svg+xml` đúng kích thước (873/829/853 B, 1303 B) |
| Fee policy USD | Đạt sau `demo-fee-policy.ps1`: quote USD 19.00, phí 1.90, policy v3 |
| Hold → quote → order (VND) | Đạt: 1 ghế VIP + 2 GA Fanpit, `2.100.000 VND`, `PendingPayment` |
| Hold → quote → order (USD) | Đạt: 1 ghế EarlyBird + 2 GA, `19.00 USD`, `PendingPayment` |
| PayPal sandbox attempt | Đạt một phần: `providerReference 6JX37400FF627902F` + approval URL sandbox; **không** có buyer approve/capture |
| Settle → Paid → vé | Đạt bằng **webhook mô phỏng local** (có nhãn, không phải bằng chứng PayPal): order `Paid`, 3 vé `Issued` |
| QR vé | Đạt: `GET /api/v1/me/tickets/{id}/qr` trả JWT ES256 (`kid=local-2026-10`) |
| Check-in bằng staff demo | Đạt: `200 result=accepted` (ghế A-10); quét lại `409 TICKET_ALREADY_USED` |
| Ảnh báo cáo | Đạt: chụp lại `datn-01…09` từ dataset mới, xem [13-demo-capture.md](13-demo-capture.md) |

**Commit gợi ý:** `Document local demo booking and sandbox flow`
