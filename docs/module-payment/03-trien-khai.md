# Payment — triển khai và nghiệm thu

> PayPal sandbox flow **CLOSED**; production readiness **GATED**. Theo dõi hardening và evidence hiện tại tại [report 2026-09-17](../reports/2026-09-17-payment-paypal-hardening.md). Các checklist lịch sử bên dưới không thay thế gate staging/downstream/migration/rollback.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: `VNPay__TmnCode`, `VNPay__HashSecret`, `VNPay__BaseUrl`, `VNPay__ReturnUrl`, `VNPay__IpnUrl`; tuyệt đối không ghi secret vào log. `HashSecret` chỉ cấp qua secret manager/environment, không commit vào appsettings.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: PaymentDbContext (đề xuất).
- Project/artefact: [Ticketing.Payment.csproj](../../production/backend/src/Modules/Ticketing.Payment/Ticketing.Payment.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `VNPAY__TmnCode` | `<merchant-code>` |
| `VNPAY__HashSecret` | `<secret>` |
| `VNPay__BaseUrl` | `https://<provider-endpoint>` |
| `VNPAY__ReturnUrl` | `https://<public-host>/payment/return` |
| `VNPAY__IpnUrl` | `https://<public-host>/api/payments/vnpay/ipn` |
| `PAYPAL_CLIENT_ID` | `<sandbox-client-id>` |
| `PAYPAL_CLIENT_SECRET` | `<sandbox-client-secret>` |
| `PAYPAL_WEBHOOK_ID` | `<sandbox-webhook-id>` |
| `PAYPAL_RETURN_URL` | `https://<public-host>/payment/paypal/return` |
| `PAYPAL_CANCEL_URL` | `https://<public-host>/payment/paypal/cancel` |

Phase 8B đã có PayPal checkout route `POST /api/payments/paypal/attempts`, verified webhook `POST /api/payments/webhooks/paypal`, capture refund và provider query adapter. Provider credentials, public webhook tunnel, sandbox run và reconciliation worker vẫn là gate.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Khi `Migrations:ApplyOnStartup=true`, bootstrap migrate `PaymentDbContext`; migration/rollback phải được review trước khi mở route.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc cho Phase 8B: PayPal/VNPAY sandbox create URL, public webhook tunnel, IPN/webhook lặp/sai chữ ký, query payment/refund, refund và reconciliation. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Trước go-live còn cần rollback drill.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="PAYMENT-001"></a>[PAYMENT-001](02-ky-thuat.md#PAYMENT-001) | POST /api/payments/paypal/attempts: happy path, auth, validation, retry/concurrency | Code/build pass; PayPal sandbox credentials and checkout evidence còn thiếu | Giữ PayPal route tắt; không tạo dữ liệu mới |
| <a id="PAYMENT-002"></a>[PAYMENT-002](02-ky-thuat.md#PAYMENT-002) | POST /api/payments/webhooks/paypal: verified signature, duplicate, amount/reference, retry | Code verification/state transition pass build; official sandbox webhook fixture/tunnel còn thiếu | Giữ webhook route tắt; không đổi state nếu verify fail |
| <a id="PAYMENT-003"></a>[PAYMENT-003](02-ky-thuat.md#PAYMENT-003) | Nội bộ từ IPN; GET /api/admin/payment-exceptions: happy path, auth, validation, retry/concurrency | Local state machine and admin query available; staging/provider evidence còn thiếu | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="PAYMENT-004"></a>[PAYMENT-004](02-ky-thuat.md#PAYMENT-004) | POST /api/admin/payments/{id}/refunds: PayPal capture refund, idempotency, timeout | Adapter/API code pass build; PayPal sandbox capture/refund evidence còn thiếu | Giữ route tắt; không mark Refunded nếu provider chưa success |
| <a id="PAYMENT-005"></a>[PAYMENT-005](02-ky-thuat.md#PAYMENT-005) | Nội bộ worker; GET /api/admin/payments/{id}: happy path, auth, validation, retry/concurrency | Expiry worker local pass; queryDR/refund-status reconciliation còn thiếu | Giữ feature flag/route tắt; không tạo dữ liệu mới |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện tắt tạo giao dịch mới; tiếp tục nhận callback/đối soát giao dịch đang mở; không rollback trạng thái tài chính bằng tay.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
